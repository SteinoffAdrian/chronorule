using ChronoRule.Core.Interfaces;
using Microsoft.Win32;

namespace ChronoRule.Core.Infrastructure;

public sealed class RegistryStartupService : IStartupService
{
    private const string RunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string AppValueName = "ChronoRule";
    private readonly IAppLogger _logger;

    public RegistryStartupService(IAppLogger logger)
    {
        _logger = logger;
    }

    public bool IsStartupEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            var value = key?.GetValue(AppValueName) as string;
            return !string.IsNullOrWhiteSpace(value);
        }
        catch (Exception ex)
        {
            _logger.Warning(nameof(RegistryStartupService), $"No se pudo leer la clave de inicio: {ex.Message}");
            return false;
        }
    }

    public void SetStartupEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key is null)
            {
                throw new InvalidOperationException("No se pudo abrir la clave de registro de inicio del usuario actual.");
            }

            if (enabled)
            {
                var exePath = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exePath))
                {
                    throw new InvalidOperationException("No se pudo determinar la ruta del ejecutable actual.");
                }

                key.SetValue(AppValueName, $"\"{exePath}\" --minimized", RegistryValueKind.String);
                _logger.Info(nameof(RegistryStartupService), "Inicio automático con Windows habilitado.");
            }
            else
            {
                if (key.GetValue(AppValueName) is not null)
                {
                    key.DeleteValue(AppValueName, throwOnMissingValue: false);
                }
                _logger.Info(nameof(RegistryStartupService), "Inicio automático con Windows deshabilitado.");
            }
        }
        catch (Exception ex)
        {
            _logger.Error(nameof(RegistryStartupService), "Error actualizando el inicio automático en el registro.", ex);
            throw;
        }
    }
}
