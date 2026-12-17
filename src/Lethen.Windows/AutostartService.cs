using System.IO;
using Microsoft.Win32;

namespace Lethen.Windows;

/// <summary>No registry mutation happens during construction or inspection.</summary>
public sealed class AutostartService
{
    private const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Lethen";
    private readonly string _command;

    public AutostartService(string? executablePath = null)
    {
        string executable = Path.GetFullPath(executablePath ?? Environment.ProcessPath
            ?? throw new InvalidOperationException("The executable path is unavailable."));
        if (executable.Contains('"') || executable.Contains('\0'))
            throw new ArgumentException("Invalid executable path.", nameof(executablePath));
        _command = $"\"{executable}\" --background";
        if (_command.Length > 260)
            throw new ArgumentException("The autostart command exceeds the Windows Run limit.", nameof(executablePath));
    }

    public string? GetCurrentCommand()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunPath, false);
        object? value = key?.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (value is null) return null;
        return value as string ?? throw new InvalidOperationException("The Lethen autostart value has an unexpected type.");
    }

    public bool IsEnabledForCurrentExecutable =>
        string.Equals(GetCurrentCommand(), _command, StringComparison.OrdinalIgnoreCase);

    /// <param name="allowReplace">Must reflect explicit confirmation of the existing mismatched value.</param>
    public void Enable(bool allowReplace = false)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunPath, true)
            ?? throw new InvalidOperationException("Autostart settings are unavailable.");
        object? current = key.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (current is not null && !string.Equals(current as string, _command, StringComparison.OrdinalIgnoreCase) && !allowReplace)
            throw new InvalidOperationException("A different Lethen autostart entry exists. Confirm replacement first.");
        key.SetValue(ValueName, _command, RegistryValueKind.String);
    }

    /// <param name="allowReplace">Explicit confirmation is also required to remove a mismatched entry.</param>
    public void Disable(bool allowReplace = false)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunPath, true);
        if (key is null) return;
        object? current = key.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (current is null) return;
        if (!string.Equals(current as string, _command, StringComparison.OrdinalIgnoreCase) && !allowReplace)
            throw new InvalidOperationException("A different Lethen autostart entry exists. Confirm removal first.");
        key.DeleteValue(ValueName, false);
    }
}

