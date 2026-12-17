using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Lethen.App.Services;
using Lethen.Storage;
using Microsoft.Win32;
using Localization = Lethen.App.Services.Localization;

namespace Lethen.App.Views;

internal sealed class HistoryUnlockWindow : Window
{
    private readonly Localization _text;
    private readonly string _directory;
    private readonly Action<char[], string>? _protect;
    private readonly Action<char[], char[], string?>? _changePassword;
    private readonly Func<char[], (LocalProfile? Profile, EncryptedHistoryStore? Store)>? _openByPassword;
    private readonly string? _generatedKey;
    private readonly string _keyFileName;
    private string? _replacementKey;
    private readonly PasswordField _password;
    private readonly PasswordField _confirmation;
    private readonly PasswordField _currentPassword;
    private readonly PasswordBox _recovery = new() { MaxLength = 128 };
    private readonly StackPanel _fields = new();
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _capsLock = new() { Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBlock _replacementStatus = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
    private readonly Button _submit;
    private readonly Button? _plain, _mode;
    private bool _recover, _opening, _keySaved;
    internal EncryptedHistoryStore? Store { get; private set; }
    internal LocalProfile? MatchedProfile { get; private set; }
    internal bool UsePlainProfile { get; private set; }
    internal bool RecoveryKeyReplaced { get; private set; }

    internal HistoryUnlockWindow(Localization text, string directory, Action<char[], string>? protect = null,
        Action<char[], char[], string?>? changePassword = null,
        Func<char[], (LocalProfile? Profile, EncryptedHistoryStore? Store)>? openByPassword = null,
        string? profileName = null)
    {
        _text = text;
        _directory = directory;
        _protect = protect;
        _changePassword = changePassword;
        _openByPassword = openByPassword;
        _currentPassword = new PasswordField(text, 0);
        _password = new PasswordField(text, 1);
        _confirmation = new PasswordField(text, 2);
        _recovery.TabIndex = 0;
        if (protect is not null) _generatedKey = EncryptedHistoryStore.NewRecoveryKey();
        _keyFileName = profileName is null ? "Lethen-recovery-key.txt" :
            $"Lethen-{string.Join("_",profileName.Split(Path.GetInvalidFileNameChars()))}-recovery-key.txt";
        Title = profileName is null ? text["EncryptionTitle"] : $"{text["EncryptionTitle"]} · {profileName}";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        bool signIn = protect is null && changePassword is null;
        WindowStartupLocation = signIn ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Canvas");
        SetResourceReference(ForegroundProperty, "Ink");
        var content = new StackPanel { Margin = new Thickness(24) };
        content.Children.Add(_fields);
        content.Children.Add(_status);
        Panel actions = signIn
            ? new UniformGrid { Rows = 1, Margin = new Thickness(-4, 16, -4, 0) }
            : new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        _submit = new Button { IsDefault = true, MinWidth = 120 };
        _submit.SetResourceReference(StyleProperty, "PrimaryButton");
        _submit.Click += async (_, _) => await SubmitAsync();
        actions.Children.Add(_submit);
        if (signIn)
        {
            if (_openByPassword is null) _mode = AddButton(actions, "EncryptionRecover", () => { _recover = true; Refresh(); });
            _plain = AddButton(actions, "EncryptionPlain", () => { UsePlainProfile = true; DialogResult = true; });
            foreach (Button button in actions.Children) button.Margin = new Thickness(4, 0, 4, 0);
        }
        StylePasswordBox(_recovery);
        content.Children.Add(actions);
        Content = content;
        Closing += (_, e) => { if (_opening) e.Cancel = true; };
        Closed += (_, _) => ClearFields();
        Loaded += (_, _) => FocusFirstInput();
        Activated += (_, _) => UpdateCapsLock();
        PreviewKeyUp += (_, e) => { if (e.Key == Key.CapsLock) UpdateCapsLock(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (!_opening) DialogResult = false;
        };
        Refresh();
    }

    private void Refresh()
    {
        _fields.Children.Clear();
        _status.Text = "";
        bool settingPassword = _protect is not null || _recover || _changePassword is not null;
        _fields.Children.Add(new TextBlock
        {
            Text = _text[_openByPassword is not null ? "ProfilesPasswordHelp" :
                _changePassword is not null ? "EncryptionChangeHelp" : _protect is not null ? "EncryptionCreateHelp" :
                _recover ? "EncryptionRecoverHelp" : "EncryptionUnlockHelp"],
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        });
        if (_recover)
        {
            AddInput(_recovery, "EncryptionRecoveryKey");
            AddButton(_fields, "EncryptionLoadKey", LoadKey).HorizontalAlignment = HorizontalAlignment.Left;
        }
        if (_changePassword is not null) AddInput(_currentPassword, "EncryptionCurrentPassword");
        AddInput(_password, _recover || _changePassword is not null ? "EncryptionNewPassword" : "EncryptionPassword");
        if (settingPassword) AddInput(_confirmation, "EncryptionConfirm");
        _capsLock.Text = _text["EncryptionCapsLock"];
        _fields.Children.Add(_capsLock);
        UpdateCapsLock();
        if (_generatedKey is not null)
        {
            AddButton(_fields, "EncryptionSaveKey", SaveKey).HorizontalAlignment = HorizontalAlignment.Left;
            _status.Text = _text["EncryptionSaveKeyRequired"];
        }
        else if (_changePassword is not null)
        {
            AddButton(_fields, "EncryptionReplaceKey", SaveReplacementKey).HorizontalAlignment = HorizontalAlignment.Left;
            _fields.Children.Add(_replacementStatus);
        }
        ClearFields();
        UpdateSubmit();
        _submit.Content = _text[_protect is not null ? "EncryptionCreate" : settingPassword ? "EncryptionResetPassword" : "EncryptionUnlock"];
        if (_mode is not null) _mode.Visibility = _recover ? Visibility.Collapsed : Visibility.Visible;
        if (IsLoaded) FocusFirstInput();
    }

    private void FocusFirstInput()
    {
        if (_changePassword is not null) _currentPassword.FocusInput();
        else if (_recover) _recovery.Focus();
        else _password.FocusInput();
    }

    private void AddInput(FrameworkElement input, string key)
    {
        _fields.Children.Add(new TextBlock { Text = _text[key] });
        input.Margin = new Thickness(0, 4, 0, 12);
        if (input is PasswordField password) password.SetLabel(_text[key]);
        else AutomationProperties.SetName(input, _text[key]);
        _fields.Children.Add(input);
    }

    private static void StylePasswordBox(PasswordBox input)
    {
        input.Height = 40;
        input.VerticalContentAlignment = VerticalAlignment.Center;
        input.SetResourceReference(StyleProperty, "DialogPasswordBox");
    }

    private Button AddButton(Panel panel, string key, Action action)
    {
        var button = new Button { Content = _text[key], Margin = new Thickness(0, 0, 8, 0) };
        button.Click += (_, _) => action();
        panel.Children.Add(button);
        return button;
    }

    private void LoadKey()
    {
        var picker = new OpenFileDialog { Filter = "Lethen recovery key (*.txt)|*.txt", CheckFileExists = true };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            using var stream = File.OpenRead(picker.FileName);
            if (stream.Length > 200) throw new InvalidDataException();
            using var reader = new StreamReader(stream);
            _recovery.Password = reader.ReadToEnd().Trim();
        }
        catch (Exception error) when (IsStorageError(error)) { _status.Text = _text["EncryptionOpenFailed"]; }
    }

    private void SaveKey()
    {
        var picker = new SaveFileDialog { FileName = _keyFileName, Filter = "Text (*.txt)|*.txt", OverwritePrompt = true };
        if (picker.ShowDialog(this) != true) return;
        try { SaveRecoveryKey(picker.FileName, overwrite: true); }
        catch (Exception error) when (IsStorageError(error)) { _status.Text = _text["EncryptionSaveFailed"]; }
    }

    internal void SaveRecoveryKey(string path, bool overwrite = false)
    {
        if (_generatedKey is null) throw new InvalidOperationException();
        WriteRecoveryKey(path,_generatedKey,overwrite);
        _keySaved = true;
        _status.Text = _text["EncryptionKeySaved"];
        UpdateSubmit();
    }

    private void SaveReplacementKey()
    {
        var picker = new SaveFileDialog { FileName = Path.GetFileNameWithoutExtension(_keyFileName) + "-new.txt",
            Filter = "Text (*.txt)|*.txt", OverwritePrompt = false };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            string key = _replacementKey ?? EncryptedHistoryStore.NewRecoveryKey();
            WriteRecoveryKey(picker.FileName,key,overwrite:false);
            _replacementKey = key;
            _replacementStatus.Text = _text["EncryptionReplacementSaved"];
            _replacementStatus.Visibility = Visibility.Visible;
            _status.Text = "";
        }
        catch (Exception error) when (IsStorageError(error)) { _status.Text = _text["EncryptionSaveFailed"]; }
    }

    private static void WriteRecoveryKey(string path,string key,bool overwrite)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        bool created = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                using (var writer = new StreamWriter(stream, leaveOpen: true)) writer.WriteLine(key);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite);
            created = false;
        }
        finally
        {
            if (created)
            {
                try { File.Delete(temporary); }
                catch (Exception error) when (IsStorageError(error)) { }
            }
        }
    }

    private async Task SubmitAsync()
    {
        if (_opening || (_protect is not null && !_keySaved)) return;
        char[] password = _password.Read(), repeat = _confirmation.Read(), recovery = CopyPassword(_recovery),
            current = _currentPassword.Read();
        try
        {
            bool settingPassword = _protect is not null || _recover || _changePassword is not null;
            if (_changePassword is not null && current.Length == 0)
            {
                _status.Text = _text["EncryptionCurrentPassword"];
                return;
            }
            if (password.Length == 0 || settingPassword &&
                !password.AsSpan().SequenceEqual(repeat))
            {
                _status.Text = _text[settingPassword ? "EncryptionPasswordInvalid" : "EncryptionPassword"];
                return;
            }
            SetOpening(true);
            _status.Text = _text["EncryptionOpening"];
            if (_protect is not null) await Task.Run(() => _protect(password, _generatedKey!));
            else if (_changePassword is not null)
            {
                await Task.Run(() => _changePassword(current,password,_replacementKey));
                RecoveryKeyReplaced = _replacementKey is not null;
            }
            else if (_openByPassword is not null)
            {
                (MatchedProfile, Store) = await Task.Run(() => _openByPassword(password));
                if (Store is null)
                {
                    _status.Text = _text["ProfilesPasswordNoMatch"];
                    return;
                }
            }
            else Store = await Task.Run(() => Open(password, recovery));
        }
        catch (AmbiguousProfilePasswordException) { _status.Text = _text["ProfilesPasswordAmbiguous"]; return; }
        catch (Exception error) when (error is AuthenticationTagMismatchException or FormatException)
        { _status.Text = _text[_changePassword is not null ? "EncryptionCurrentPasswordWrong" : _recover ? "EncryptionRecoveryFailed" : "EncryptionAuthenticationFailed"]; return; }
        catch (Exception error) when (IsStorageError(error))
        { _status.Text = _text[_changePassword is not null ? "EncryptionChangeFailed" : _protect is not null ? "EncryptionProtectFailed" : "EncryptionOpenFailed"]; return; }
        finally
        {
            Array.Clear(password); Array.Clear(repeat); Array.Clear(recovery); Array.Clear(current);
            if (_opening)
            {
                ClearFields();
                SetOpening(false);
                FocusFirstInput();
            }
        }
        DialogResult = true;
    }

    private EncryptedHistoryStore Open(char[] password, char[] recovery)
    {
        if (!_recover) return EncryptedHistoryStore.OpenProtectedProfile(_directory, password);
        var store = EncryptedHistoryStore.OpenProtectedProfile(_directory, recovery, recovery: true);
        try { store.ResetProfilePassword(password); return store; }
        catch { store.Dispose(); throw; }
    }

    private void SetOpening(bool opening)
    {
        _opening = opening;
        _fields.IsEnabled = !opening;
        UpdateSubmit();
        if (_plain is not null) _plain.IsEnabled = !opening;
        if (_mode is not null) _mode.IsEnabled = !opening;
    }

    private void UpdateSubmit() => _submit.IsEnabled = !_opening && (_protect is null || _keySaved);

    private void UpdateCapsLock() => _capsLock.Visibility = Keyboard.IsKeyToggled(Key.CapsLock) ? Visibility.Visible : Visibility.Collapsed;

    private void ClearFields()
    {
        _password.Clear();
        _confirmation.Clear();
        _currentPassword.Clear();
        _recovery.Clear();
    }

    private sealed class PasswordField : Grid
    {
        private readonly Localization _text;
        private readonly PasswordBox _masked = new() { MaxLength = 1024 };
        private readonly TextBox _visible = new()
        {
            MaxLength = 1024, Height = 40, Visibility = Visibility.Collapsed, IsUndoEnabled = false,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        private readonly Button _eye = new() { Width = 40, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(0) };
        private readonly System.Windows.Shapes.Path _icon = new();

        internal PasswordField(Localization text, int tabIndex)
        {
            _text = text;
            _masked.TabIndex = _visible.TabIndex = tabIndex;
            _eye.TabIndex = tabIndex + 4;
            StylePasswordBox(_masked);
            ColumnDefinitions.Add(new ColumnDefinition());
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Children.Add(_masked);
            Children.Add(_visible);
            SetColumn(_eye, 1);
            Children.Add(_eye);
            _eye.Content = _icon;
            _icon.SetResourceReference(StyleProperty,"VectorIcon");
            _eye.Click += (_, _) => Toggle();
            DataObject.AddCopyingHandler(_visible, (_, args) => args.CancelCommand());
            UpdateIcon();
        }

        private bool IsRevealed => _visible.Visibility == Visibility.Visible;

        internal void SetLabel(string label)
        {
            AutomationProperties.SetName(_masked, label);
            AutomationProperties.SetName(_visible, label);
        }

        internal void FocusInput()
        {
            if (IsRevealed) _visible.Focus();
            else _masked.Focus();
        }

        internal char[] Read() => IsRevealed ? _visible.Text.ToCharArray() : CopyPassword(_masked);

        internal void Clear()
        {
            _masked.Clear();
            _visible.Clear();
            _visible.Visibility = Visibility.Collapsed;
            _masked.Visibility = Visibility.Visible;
            UpdateIcon();
        }

        private void Toggle()
        {
            if (IsRevealed)
            {
                _masked.Password = _visible.Text;
                _visible.Clear();
                _visible.Visibility = Visibility.Collapsed;
                _masked.Visibility = Visibility.Visible;
            }
            else
            {
                _visible.Text = _masked.Password;
                _masked.Clear();
                _visible.Visibility = Visibility.Visible;
                _masked.Visibility = Visibility.Collapsed;
                _visible.CaretIndex = _visible.Text.Length;
            }
            UpdateIcon();
            FocusInput();
        }

        private void UpdateIcon()
        {
            _icon.SetResourceReference(System.Windows.Shapes.Path.DataProperty,IsRevealed?"IconEyeClosed":"IconEye");
            string label = _text[IsRevealed ? "EncryptionHidePassword" : "EncryptionShowPassword"];
            _eye.ToolTip = label;
            AutomationProperties.SetName(_eye, label);
        }
    }

    private static bool IsStorageError(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or SecurityException or
            JsonException or CryptographicException or InvalidOperationException;

    private static char[] CopyPassword(PasswordBox input)
    {
        using var secret = input.SecurePassword;
        var result = new char[secret.Length];
        var pointer = Marshal.SecureStringToGlobalAllocUnicode(secret);
        try { Marshal.Copy(pointer, result, 0, result.Length); }
        finally { Marshal.ZeroFreeGlobalAllocUnicode(pointer); }
        return result;
    }
}
