using System.Collections.Concurrent;
using System.Globalization;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;

namespace ChronoRule.Core.Services;

public sealed class VariableService : IVariableService
{
    private readonly IVariableRepository _repository;
    private readonly IAppLogger _logger;
    private readonly ConcurrentDictionary<string, AutomationVariable> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private bool _initialized;
    private string _currentDayKey = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public event EventHandler? VariablesChanged;

    public VariableService(IVariableRepository repository, IAppLogger logger)
    {
        _repository = repository;
        _logger = logger;
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        if (_initialized)
        {
            await EnsureDailyRolloverAsync(ct).ConfigureAwait(false);
            return;
        }

        await _initLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_initialized)
            {
                return;
            }

            var items = await _repository.GetAllAsync(ct).ConfigureAwait(false);
            _cache.Clear();
            foreach (var item in items)
            {
                item.Id = AutomationVariable.BuildCompositeId(item.Scope, item.RuleId, item.Key);
                _cache[item.Id] = item;
            }

            _initialized = true;
            await ResetStaleDailyVariablesLockedAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _initLock.Release();
        }
    }

    public async Task<IReadOnlyList<AutomationVariable>> GetAllAsync(CancellationToken ct = default)
    {
        await InitializeAsync(ct).ConfigureAwait(false);
        return _cache.Values
            .OrderBy(v => v.Scope)
            .ThenBy(v => v.Key, StringComparer.OrdinalIgnoreCase)
            .Select(v => v.Clone())
            .ToList();
    }

    public async Task<AutomationVariable?> GetAsync(VariableScope scope, string key, Guid? ruleId = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        await InitializeAsync(ct).ConfigureAwait(false);
        var compKey = AutomationVariable.BuildCompositeId(scope, ruleId, key);
        return _cache.TryGetValue(compKey, out var found) ? found.Clone() : null;
    }

    public async Task<string?> TryGetValueAsync(VariableScope scope, string key, Guid? ruleId = null, CancellationToken ct = default)
    {
        var variable = await GetAsync(scope, key, ruleId, ct).ConfigureAwait(false);
        return variable?.Value;
    }

    public async Task<AutomationVariable> SetAsync(
        VariableScope scope,
        string key,
        VariableDataType dataType,
        string value,
        Guid? ruleId = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new ArgumentException("Variable key cannot be empty.", nameof(key));
        }

        await InitializeAsync(ct).ConfigureAwait(false);
        var trimmedKey = key.Trim();
        var effectiveRuleId = scope == VariableScope.Rule ? ruleId : null;
        var compKey = AutomationVariable.BuildCompositeId(scope, effectiveRuleId, trimmedKey);
        var normalizedValue = FormatValueForType(dataType, value);
        var today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var variable = new AutomationVariable
        {
            Id = compKey,
            Scope = scope,
            RuleId = effectiveRuleId,
            Key = trimmedKey,
            DataType = dataType,
            Value = normalizedValue,
            DayKey = scope == VariableScope.Daily ? today : string.Empty,
            UpdatedUtc = DateTime.UtcNow
        };

        await _repository.UpsertAsync(variable, ct).ConfigureAwait(false);
        _cache[compKey] = variable;
        VariablesChanged?.Invoke(this, EventArgs.Empty);
        return variable.Clone();
    }

    public async Task<AutomationVariable> MutateAsync(
        VariableScope scope,
        string key,
        VariableDataType dataType,
        VariableOperation operation,
        string operand,
        Guid? ruleId = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new ArgumentException("Variable key cannot be empty.", nameof(key));
        }

        await InitializeAsync(ct).ConfigureAwait(false);
        var trimmedKey = key.Trim();
        var effectiveRuleId = scope == VariableScope.Rule ? ruleId : null;
        var compKey = AutomationVariable.BuildCompositeId(scope, effectiveRuleId, trimmedKey);

        _cache.TryGetValue(compKey, out var existing);
        var effectiveType = existing?.DataType ?? dataType;
        var currentVal = existing?.Value ?? AutomationVariable.GetDefaultValueForType(effectiveType);

        string nextVal = operation switch
        {
            VariableOperation.Set => operand ?? string.Empty,
            VariableOperation.Clear => AutomationVariable.GetDefaultValueForType(effectiveType),
            VariableOperation.Append => currentVal + (operand ?? string.Empty),
            VariableOperation.Toggle => (!ParseBool(currentVal)).ToString().ToLowerInvariant(),
            VariableOperation.Increment => FormatNumber(ParseNumber(currentVal) + (string.IsNullOrWhiteSpace(operand) ? 1d : ParseNumber(operand, 1d))),
            VariableOperation.Decrement => FormatNumber(ParseNumber(currentVal) - (string.IsNullOrWhiteSpace(operand) ? 1d : ParseNumber(operand, 1d))),
            _ => operand ?? string.Empty
        };

        if (operation is VariableOperation.Increment or VariableOperation.Decrement)
        {
            effectiveType = VariableDataType.Number;
        }
        else if (operation == VariableOperation.Toggle)
        {
            effectiveType = VariableDataType.Boolean;
        }

        return await SetAsync(scope, trimmedKey, effectiveType, nextVal, effectiveRuleId, ct).ConfigureAwait(false);
    }

    public async Task DeleteAsync(string compositeKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(compositeKey))
        {
            return;
        }

        await InitializeAsync(ct).ConfigureAwait(false);
        await _repository.DeleteAsync(compositeKey, ct).ConfigureAwait(false);
        _cache.TryRemove(compositeKey, out _);
        VariablesChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task ResetDailyStateAsync(CancellationToken ct = default)
    {
        await InitializeAsync(ct).ConfigureAwait(false);
        var today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        _currentDayKey = today;

        await _repository.ResetDailyVariablesAsync(today, ct).ConfigureAwait(false);

        int count = 0;
        foreach (var item in _cache.Values.Where(v => v.Scope == VariableScope.Daily))
        {
            item.Value = AutomationVariable.GetDefaultValueForType(item.DataType);
            item.DayKey = today;
            item.UpdatedUtc = DateTime.UtcNow;
            count++;
        }

        if (count > 0)
        {
            _logger.Info(nameof(VariableService), $"Estado diario reiniciado ({count} variables).");
        }
        VariablesChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task EnsureDailyRolloverAsync(CancellationToken ct = default)
    {
        var today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        bool hasStale = _cache.Values.Any(v => v.Scope == VariableScope.Daily && !string.Equals(v.DayKey, today, StringComparison.Ordinal));
        if (!string.Equals(_currentDayKey, today, StringComparison.Ordinal) || hasStale)
        {
            await ResetDailyStateAsync(ct).ConfigureAwait(false);
        }
    }

    public IReadOnlyDictionary<string, string> GetSnapshot(Guid? ruleId = null)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (!string.Equals(_currentDayKey, today, StringComparison.Ordinal))
        {
            _currentDayKey = today;
            foreach (var v in _cache.Values.Where(x => x.Scope == VariableScope.Daily))
            {
                v.Value = AutomationVariable.GetDefaultValueForType(v.DataType);
                v.DayKey = today;
            }
        }

        foreach (var v in _cache.Values)
        {
            if (v.Scope == VariableScope.Global)
            {
                dict[$"global.{v.Key}"] = v.Value;
                dict.TryAdd($"var.{v.Key}", v.Value);
            }
            else if (v.Scope == VariableScope.Daily)
            {
                dict[$"daily.{v.Key}"] = v.Value;
                dict[$"var.{v.Key}"] = v.Value;
            }
            else if (v.Scope == VariableScope.Rule && ruleId.HasValue && v.RuleId == ruleId.Value)
            {
                dict[$"rulevar.{v.Key}"] = v.Value;
                dict[$"var.{v.Key}"] = v.Value;
            }
        }

        return dict;
    }

    private async Task ResetStaleDailyVariablesLockedAsync(CancellationToken ct)
    {
        var today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        _currentDayKey = today;
        bool hasStale = _cache.Values.Any(v => v.Scope == VariableScope.Daily && !string.Equals(v.DayKey, today, StringComparison.Ordinal));
        if (!hasStale)
        {
            return;
        }

        await _repository.ResetDailyVariablesAsync(today, ct).ConfigureAwait(false);
        foreach (var item in _cache.Values.Where(v => v.Scope == VariableScope.Daily))
        {
            item.Value = AutomationVariable.GetDefaultValueForType(item.DataType);
            item.DayKey = today;
            item.UpdatedUtc = DateTime.UtcNow;
        }
    }

    private static string FormatValueForType(VariableDataType dataType, string? value)
    {
        var raw = value ?? string.Empty;
        return dataType switch
        {
            VariableDataType.Number => FormatNumber(ParseNumber(raw)),
            VariableDataType.Boolean => ParseBool(raw) ? "true" : "false",
            VariableDataType.DateTime => DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt)
                ? dt.ToString("O")
                : (string.IsNullOrWhiteSpace(raw) ? DateTime.Now.ToString("O") : raw.Trim()),
            _ => raw
        };
    }

    private static double ParseNumber(string? raw, double fallback = 0d)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        return double.TryParse(raw.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var val)
            ? val
            : fallback;
    }

    private static string FormatNumber(double val)
    {
        return Math.Abs(val - Math.Round(val)) < 1e-9
            ? Math.Round(val).ToString(CultureInfo.InvariantCulture)
            : val.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private static bool ParseBool(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var s = raw.Trim();
        return string.Equals(s, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, "1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, "si", StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, "sí", StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, "yes", StringComparison.OrdinalIgnoreCase);
    }
}
