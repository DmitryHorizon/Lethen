using System.Security;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Lethen.App.Services;
using Localization = Lethen.App.Services.Localization;

namespace Lethen.App.Views;

internal sealed class ProfilePickerWindow : Window
{
    internal LocalProfile? Selection { get; private set; }
    internal bool ByPassword { get; private set; }

    internal ProfilePickerWindow(Localization text, IReadOnlyList<LocalProfile> profiles, bool forDeletion = false)
    {
        Title = text[forDeletion ? "ProfilesDelete" : "ProfilesTitle"];
        Width = 440;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty, "Canvas");
        SetResourceReference(ForegroundProperty, "Ink");
        var content = new StackPanel { Margin = new Thickness(24) };
        var choices = profiles.Select(profile => new Choice(profile,
            profile.IsProtected ? $"{profile.Name} · {text["ProfilesProtected"]}" : profile.Name)).ToList();
        var picker = new ComboBox { ItemsSource = choices, DisplayMemberPath = nameof(Choice.Label), SelectedIndex = forDeletion ? -1 : 0 };
        AutomationProperties.SetName(picker, text[forDeletion ? "ProfilesDeletePick" : "ProfilesTitle"]);
        if (forDeletion)
            content.Children.Add(new TextBlock { Text = text["ProfilesDeletePick"], Margin = new Thickness(0, 0, 0, 8) });
        content.Children.Add(picker);
        var actions = new DockPanel { Margin = new Thickness(0, 16, 0, 0), LastChildFill = false };
        if (!forDeletion && profiles.Any(profile => profile.IsProtected))
        {
            var password = new Button { Content = text["ProfilesOpenByPassword"], Margin = new Thickness(0, 0, 8, 0) };
            password.Click += (_, _) => { ByPassword = true; DialogResult = true; };
            actions.Children.Add(password);
        }
        var open = new Button { Content = text[forDeletion ? "ProfilesDeleteConfirm" : "EncryptionUnlock"],
            MinWidth = 120, IsDefault = !forDeletion, IsEnabled = !forDeletion };
        picker.SelectionChanged += (_, _) => open.IsEnabled = picker.SelectedItem is not null;
        open.SetResourceReference(StyleProperty, "PrimaryButton");
        open.Click += (_, _) =>
        {
            if (picker.SelectedItem is not Choice choice) return;
            Selection = choice.Profile;
            DialogResult = true;
        };
        DockPanel.SetDock(open, Dock.Right);
        actions.Children.Add(open);
        content.Children.Add(actions);
        Content = content;
        Loaded += (_, _) => picker.Focus();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Escape || picker.IsDropDownOpen) return;
            e.Handled = true;
            DialogResult = false;
        };
    }

    private sealed record Choice(LocalProfile Profile, string Label);
}

internal sealed class ProfileNameWindow : Window
{
    internal string ProfileName { get; private set; } = "";
    internal bool Protect { get; private set; }

    internal ProfileNameWindow(Localization text, Func<string, bool> canUseName, string? initialName = null)
    {
        bool renaming = initialName is not null;
        Title = text[renaming ? "ProfilesRename" : "ProfilesCreate"];
        Width = 420;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Canvas");
        SetResourceReference(ForegroundProperty, "Ink");
        var content = new StackPanel { Margin = new Thickness(24) };
        var name = new TextBox { Text = initialName ?? "", MaxLength = 48, Margin = new Thickness(0, 6, 0, 12) };
        AutomationProperties.SetName(name, text["ProfilesName"]);
        content.Children.Add(new TextBlock { Text = text["ProfilesName"] });
        content.Children.Add(name);
        var protect = new CheckBox { Content = text["ProfilesProtect"] };
        if (!renaming)
        {
            content.Children.Add(new TextBlock { Text = text["ProfilesCreateHelp"], TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
            content.Children.Add(protect);
        }
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        content.Children.Add(status);
        var create = new Button { Content = text[renaming ? "ProfilesSaveName" : "ProfilesCreateConfirm"], MinWidth = 120, IsDefault = true,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        create.SetResourceReference(StyleProperty, "PrimaryButton");
        create.Click += (_, _) =>
        {
            string candidate = name.Text.Trim();
            try
            {
                if (!canUseName(candidate)) { status.Text = text["ProfilesNameInvalid"]; return; }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException)
            { status.Text = text["ProfilesUnavailable"]; return; }
            ProfileName = candidate;
            Protect = protect.IsChecked == true;
            DialogResult = true;
        };
        content.Children.Add(create);
        Content = content;
        Loaded += (_, _) => { name.Focus(); if (renaming) name.SelectAll(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Escape) return;
            e.Handled = true;
            DialogResult = false;
        };
    }
}
