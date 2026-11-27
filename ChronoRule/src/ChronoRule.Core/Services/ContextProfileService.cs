using System.Globalization;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;

namespace ChronoRule.Core.Services;

public sealed class ContextProfileService : IContextProfileService
{
    private readonly IContextProfileRepository _repository;
    private readonly ISettingsService _settingsService;
    private readonly IAppLogger _logger;
    private readonly object _sync = new();

    private List<ContextProfile> _profiles = new();
    private ContextProfile? _activeProfile;
    private bool _lastSwitchWasAutomatic;

    public ContextProfile? ActiveProfile
    {
        get { lock (_sync) return _activeProfile?.Clone(); }
    }

    public event EventHandler<ContextProfileChangedEventArgs>? ActiveProfileChanged;

    public ContextProfileService(
        IContextProfileRepository repository,
        ISettingsService settingsService,
        IAppLogger logger)
    {
        _repository = repository;
        _settingsService = settingsService;
        _logger = logger;
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        var all = await _repository.GetAllAsync(ct).ConfigureAwait(false);
        ContextProfile? initial;
        lock (_sync)
        {
            _profiles = all;
            var savedId = _settingsService.Current.ActiveContextProfileId;
            initial = (savedId.HasValue ? _profiles.FirstOrDefault(p => p.Id == savedId.Value && p.IsEnabled) : null)
                ?? _profiles.FirstOrDefault(p => p.IsDefault && p.IsEnabled)
                ?? _profiles.FirstOrDefault(p => p.IsEnabled);
            _activeProfile = initial;
        }
    }

    public async Task<IReadOnlyList<ContextProfile>> GetAllAsync(CancellationToken ct = default)
    {
        var list = await _repository.GetAllAsync(ct).ConfigureAwait(false);
        lock (_sync)
        {
            _profiles = list;
            return list.Select(p => p.Clone()).ToList();
        }
    }

    public async Task<ContextProfile?> SetActiveProfileAsync(
        Guid? profileId,
        bool isAutomatic = false,
        string reason = "",
        CancellationToken ct = default)
    {
        ContextProfile? previous;
        ContextProfile? next;

        lock (_sync)
        {
            previous = _activeProfile;
            next = profileId.HasValue
                ? _profiles.FirstOrDefault(p => p.Id == profileId.Value && p.IsEnabled)
                : _profiles.FirstOrDefault(p => p.IsDefault && p.IsEnabled);

            if (next is null)
            {
                return previous?.Clone();
            }

            if (previous?.Id == next.Id)
            {
                return next.Clone();
            }

            _activeProfile = next;
            _lastSwitchWasAutomatic = isAutomatic;
        }

        try
        {
            var updated = _settingsService.Current.Clone();
            updated.ActiveContextProfileId = next.Id;
            await _settingsService.SaveAsync(updated, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Warning(nameof(ContextProfileService), $"No se pudo persistir perfil activo: {ex.Message}");
        }

        _logger.Info(nameof(ContextProfileService), $"Perfil de contexto activo: '{next.Name}' (auto={isAutomatic}, motivo='{reason}').");
        ActiveProfileChanged?.Invoke(this, new ContextProfileChangedEventArgs
        {
            PreviousProfile = previous?.Clone(),
            CurrentProfile = next.Clone(),
            IsAutomaticSwitch = isAutomatic,
            Reason = reason
        });

        return next.Clone();
    }

    public async Task<ContextProfile> SaveProfileAsync(ContextProfile profile, CancellationToken ct = default)
    {
        await _repository.SaveAsync(profile, ct).ConfigureAwait(false);
        var refreshed = await _repository.GetAllAsync(ct).ConfigureAwait(false);
        lock (_sync)
        {
            _profiles = refreshed;
            if (_activeProfile is not null && _activeProfile.Id == profile.Id)
            {
                _activeProfile = _profiles.FirstOrDefault(p => p.Id == profile.Id) ?? _activeProfile;
            }
        }
        return profile.Clone();
    }

    public async Task DeleteProfileAsync(Guid profileId, CancellationToken ct = default)
    {
        await _repository.DeleteAsync(profileId, ct).ConfigureAwait(false);
        var refreshed = await _repository.GetAllAsync(ct).ConfigureAwait(false);
        ContextProfile? fallbackToActivate = null;

        lock (_sync)
        {
            _profiles = refreshed;
            if (_activeProfile?.Id == profileId)
            {
                fallbackToActivate = _profiles.FirstOrDefault(p => p.IsDefault) ?? _profiles.FirstOrDefault();
            }
        }

        if (fallbackToActivate is not null)
        {
            await SetActiveProfileAsync(fallbackToActivate.Id, isAutomatic: true, reason: "Perfil anterior eliminado", ct).ConfigureAwait(false);
        }
    }

    public async Task EvaluateAutoSwitchAsync(
        string? wifiSsid,
        IReadOnlyCollection<string> runningProcesses,
        bool isOnBattery,
        int externalMonitorCount,
        bool isMediaActive,
        DateTime nowLocal,
        CancellationToken ct = default)
    {
        if (!_settingsService.Current.AutoSwitchContextProfiles)
        {
            return;
        }

        List<ContextProfile> snapshot;
        ContextProfile? current;
        bool lastAuto;
        lock (_sync)
        {
            snapshot = _profiles.Where(p => p.IsEnabled).ToList();
            current = _activeProfile;
            lastAuto = _lastSwitchWasAutomatic;
        }

        ContextProfile? bestMatch = null;
        int bestScore = 0;

        foreach (var profile in snapshot)
        {
            int score = ScoreAutoMatch(profile, wifiSsid, runningProcesses, isOnBattery, externalMonitorCount, isMediaActive, nowLocal);
            if (score > bestScore)
            {
                bestScore = score;
                bestMatch = profile;
            }
        }

        if (bestMatch is not null && current?.Id != bestMatch.Id)
        {
            await SetActiveProfileAsync(bestMatch.Id, isAutomatic: true, reason: "Coincidencia automática de contexto", ct).ConfigureAwait(false);
        }
        else if (bestMatch is null && lastAuto)
        {
            var defaultProfile = snapshot.FirstOrDefault(p => p.IsDefault);
            if (defaultProfile is not null && current?.Id != defaultProfile.Id)
            {
                await SetActiveProfileAsync(defaultProfile.Id, isAutomatic: true, reason: "Regreso a perfil predeterminado", ct).ConfigureAwait(false);
            }
        }
    }

    private static int ScoreAutoMatch(
        ContextProfile profile,
        string? wifiSsid,
        IReadOnlyCollection<string> runningProcesses,
        bool isOnBattery,
        int externalMonitorCount,
        bool isMediaActive,
        DateTime nowLocal)
    {
        bool hasAnyRule = false;
        int score = 0;

        if (!string.IsNullOrWhiteSpace(profile.AutoMatchWifiSsids))
        {
            hasAnyRule = true;
            var ssids = profile.AutoMatchWifiSsids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (string.IsNullOrWhiteSpace(wifiSsid) || !ssids.Any(s => string.Equals(s, wifiSsid.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                return 0;
            }
            score += 3;
        }

        if (!string.IsNullOrWhiteSpace(profile.AutoMatchProcessNames))
        {
            hasAnyRule = true;
            var procs = profile.AutoMatchProcessNames.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            bool anyRunning = procs.Any(p =>
            {
                var norm = SecurityGuard.NormalizeProcessName(p);
                return runningProcesses.Contains(norm, StringComparer.OrdinalIgnoreCase);
            });
            if (!anyRunning)
            {
                return 0;
            }
            score += 2;
        }

        if (profile.AutoMatchOnlyOnBattery)
        {
            hasAnyRule = true;
            if (!isOnBattery) return 0;
            score += 2;
        }

        if (profile.AutoMatchRequiresExternalMonitor)
        {
            hasAnyRule = true;
            if (externalMonitorCount < 2) return 0;
            score += 2;
        }

        if (profile.AutoMatchCameraOrMicActive)
        {
            hasAnyRule = true;
            if (!isMediaActive) return 0;
            score += 4;
        }

        if (!string.IsNullOrWhiteSpace(profile.AutoMatchTimeStart) && !string.IsNullOrWhiteSpace(profile.AutoMatchTimeEnd))
        {
            hasAnyRule = true;
            if (!TimeSpan.TryParse(profile.AutoMatchTimeStart, CultureInfo.InvariantCulture, out var start) ||
                !TimeSpan.TryParse(profile.AutoMatchTimeEnd, CultureInfo.InvariantCulture, out var end))
            {
                return 0;
            }

            var current = nowLocal.TimeOfDay;
            bool inRange = start <= end
                ? current >= start && current <= end
                : current >= start || current <= end;
            if (!inRange) return 0;
            score += 1;
        }

        return hasAnyRule ? score : 0;
    }
}
