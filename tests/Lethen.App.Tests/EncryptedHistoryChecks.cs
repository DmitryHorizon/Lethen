using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Lethen.App;
using Lethen.App.Services;
using Lethen.App.Views;
using Lethen.Core;
using Lethen.Storage;
using Lethen.Windows;

internal static partial class Program
{
    private static async Task CheckEncryptedHistory(App app)
    {
        int checks = 0;
        void Check(bool condition, string label)
        {
            if (!condition) throw new Exception(label);
            checks++;
            Console.WriteLine("PASS " + label);
        }

        string profile = Directory.CreateTempSubdirectory("Lethen-encrypted-fixture-").FullName;
        string data = Path.Combine(profile, "Data");
        string file = Path.Combine(data, "history.lethen");
        string legacyFile = Path.Combine(data, "history.db");
        Directory.CreateDirectory(data);
        File.WriteAllText(legacyFile, "legacy fixture, untouched");
        const string password = "synthetic test passphrase 437";
        const string text = "encrypted clipboard content 920";
        const string collection = "synthetic private collection 325";
        const string sourcePath = @"C:\Synthetic\Sender.exe";
        Guid boot = Guid.NewGuid();
        HistoryPersistence Persist(MemoryHistoryStore history, bool create, int sequence = 23) =>
            new(history, profile, ClipboardPayloadValidator.TryValidateAndDescribe, () => boot, () => sequence,
                EncryptedHistoryStore.Open(data, password, create));
        var payload = Encoding.Unicode.GetBytes(text + "\0");

        using (var history = new MemoryHistoryStore())
        using (var persistence = Persist(history, true))
        {
            persistence.Configure(new());
            Check(persistence.IsActive && history.Entries.Count == 0, "The encrypted profile starts without loading the old SQLite file");
            history.Add(new(1, sourcePath, new Dictionary<string, byte[]> { ["UnicodeText"] = payload }));
            var id = history.Entries.Single().Id;
            var group = history.CreateCollection(collection);
            history.TogglePin(id);
            history.SetCollectionMembership(id, group.Id, true);
            history.Add(new(2, null, new Dictionary<string, byte[]> { ["UnicodeText"] = Encoding.Unicode.GetBytes("ordinary synthetic entry\0") }));
            await persistence.FlushAsync();
            Check(persistence.Error is null && File.Exists(file), "Autosave creates an encrypted archive");
        }

        byte[] before = File.ReadAllBytes(file);
        Check(before.AsSpan().StartsWith("LTHNENC1"u8) && before.AsSpan().IndexOf(Encoding.UTF8.GetBytes(collection)) < 0 &&
            before.AsSpan().IndexOf(Encoding.UTF8.GetBytes("Sender.exe")) < 0 &&
            before.AsSpan().IndexOf(Encoding.UTF8.GetBytes(Convert.ToBase64String(payload))) < 0 &&
            before.AsSpan().IndexOf(Encoding.UTF8.GetBytes(password)) < 0, "Encrypted bytes expose neither sample content, metadata nor password");
        Check(File.ReadAllText(legacyFile) == "legacy fixture, untouched" && Directory.GetFiles(data).Length == 2,
            "Saving creates no plaintext history, journal or migration file");

        bool wrong = false;
        try { using var rejected = EncryptedHistoryStore.Open(data, "wrong synthetic password", false); }
        catch (AuthenticationTagMismatchException) { wrong = true; }
        Check(wrong && File.ReadAllBytes(file).SequenceEqual(before), "A wrong password leaves the existing encrypted archive unchanged");

        using (var history = new MemoryHistoryStore())
        using (var persistence = Persist(history, false))
        {
            persistence.Configure(new());
            Check(history.Entries.Count == 2 && history.Entries.Any(e => e.Text == text && e.IsPinned) &&
                history.Collections.Single().Name == collection, "A restart restores both kinds of entries and the collection");
        }
        var rewritten = File.ReadAllBytes(file);
        Check(!rewritten.AsSpan(24, 12).SequenceEqual(before.AsSpan(24, 12)), "Each commit uses a different nonce");
        using (var history = new MemoryHistoryStore())
        using (var persistence = Persist(history, false, 24))
        {
            persistence.Configure(new());
            Check(history.Entries.Count == 1 && history.Entries[0].Text == text && history.Entries[0].CollectionIds.Count == 1,
                "A confirmed new boot still clears only unprotected history");
        }
        using (var unlocked = EncryptedHistoryStore.Open(data, password, false))
        {
            var archive = unlocked.TakeInitialArchive()!;
            var corrupt = File.ReadAllBytes(file);
            corrupt[^1] ^= 1;
            File.WriteAllBytes(file, corrupt);
            Check(unlocked.Save(archive).Error == "HistoryStorageChanged" && File.ReadAllBytes(file).SequenceEqual(corrupt),
                "An externally changed archive is never overwritten by autosave");
            bool rejectedTampering = false;
            try { using var rejected = EncryptedHistoryStore.Open(data, password, false); }
            catch (AuthenticationTagMismatchException) { rejectedTampering = true; }
            Check(rejectedTampering && Directory.GetFiles(data).Length == 2, "Tampering is detected and temporary encrypted files are cleaned up");
        }

        using (var full = EncryptedHistoryStore.Open(Directory.CreateTempSubdirectory("Lethen-full-encrypted-").FullName, password, true))
        {
            byte[] image = new byte[MemoryHistoryStore.MaximumItemBytes];
            var entries = Enumerable.Range(0, 4).Select(_ => new HistoryRecord(Guid.NewGuid(), DateTimeOffset.UtcNow, false, null,
                new Dictionary<string, byte[]> { ["PNG"] = image }, [])).ToArray();
            var clock = Stopwatch.StartNew();
            Check(full.Save(new(HistoryArchive.CurrentSchemaVersion, [], entries)).Success, "The encrypted format fits a full 32 MiB history");
            Console.WriteLine($"Synthetic 32 MiB encrypted save: {clock.ElapsedMilliseconds} ms");
        }
        var dialog = new HistoryUnlockWindow(app.Text, data);
        Check(dialog.Title == app.Text["EncryptionTitle"], "The unlock dialog initializes on the normal WPF resources");
        dialog.Close();

        string profileRoot = Directory.CreateTempSubdirectory("Lethen-optional-protection-").FullName;
        string profileData = Path.Combine(profileRoot, "Data");
        string profileFile = Path.Combine(profileData, "history.db");
        string backup = Path.Combine(profileRoot, "test-backup.lethen");
        string recoveryKey = EncryptedHistoryStore.NewRecoveryKey();
        const string shortPassword = "p7";
        const string newPassword = "q";
        HistoryPersistence ProfilePersistence(MemoryHistoryStore history, string directory, EncryptedHistoryStore? unlocked = null) =>
            new(history, directory, ClipboardPayloadValidator.TryValidateAndDescribe, () => boot, () => 23, unlocked);

        using (var history = new MemoryHistoryStore())
        using (var persistence = ProfilePersistence(history, profileRoot))
        {
            persistence.Configure(new());
            Check(!persistence.IsProtected && !EncryptedHistoryStore.IsProtectedProfile(profileData), "A fresh profile starts without a password");
            history.Add(new(1, sourcePath, new Dictionary<string, byte[]> { ["UnicodeText"] = payload }));
            var id = history.Entries.Single().Id;
            var group = history.CreateCollection(collection);
            history.TogglePin(id);
            history.SetCollectionMembership(id, group.Id, true);
            await persistence.FlushAsync();
            var original = File.ReadAllBytes(profileFile);
            bool failed = false;
            try { persistence.EnableProtection(password.ToCharArray(), "invalid key"); }
            catch (FormatException) { failed = true; }
            Check(failed && !persistence.IsProtected && File.ReadAllBytes(profileFile).SequenceEqual(original),
                "A failed conversion leaves the SQLite history intact");

            persistence.EnableProtection(shortPassword.ToCharArray(), recoveryKey);
            Check(persistence.IsProtected && EncryptedHistoryStore.IsProtectedProfile(profileData), "Protection replaces the existing database in place");
            var protectedFile = File.ReadAllBytes(profileFile);
            Check(Directory.GetFiles(profileData).All(path => Path.GetFileName(path) is "history.db" or "legacy-imported.flag") &&
                protectedFile.AsSpan().IndexOf(Encoding.UTF8.GetBytes(collection)) < 0 &&
                protectedFile.AsSpan().IndexOf(Encoding.UTF8.GetBytes(recoveryKey)) < 0,
                "Conversion leaves no companion plaintext database and exposes neither collection nor recovery key");
            persistence.BackupProtection(backup);
            Check(File.ReadAllBytes(backup).SequenceEqual(protectedFile), "The saved backup is an exact encrypted archive");
        }

        bool badKey = false;
        var beforeRecovery = File.ReadAllBytes(profileFile);
        try { using var rejected = EncryptedHistoryStore.OpenProtectedProfile(profileData, EncryptedHistoryStore.NewRecoveryKey(), recovery: true); }
        catch (AuthenticationTagMismatchException) { badKey = true; }
        Check(badKey && File.ReadAllBytes(profileFile).SequenceEqual(beforeRecovery), "An incorrect recovery key leaves the file intact");
        using (var recovered = EncryptedHistoryStore.OpenProtectedProfile(profileData, recoveryKey, recovery: true))
            recovered.ResetProfilePassword(newPassword);
        using (var recoveredAgain = EncryptedHistoryStore.OpenProtectedProfile(profileData, recoveryKey, recovery: true))
            Check(recoveredAgain.TakeInitialArchive()!.Entries.Count == 1, "The saved recovery key still opens the profile after resetting its password");
        const string changedPassword = "p9";
        var beforeChange = File.ReadAllBytes(profileFile);
        using (var open = EncryptedHistoryStore.OpenProtectedProfile(profileData, newPassword))
        {
            bool wrongCurrent = false;
            try { open.ChangeProfilePassword("wrong", changedPassword); }
            catch (AuthenticationTagMismatchException) { wrongCurrent = true; }
            Check(wrongCurrent && File.ReadAllBytes(profileFile).SequenceEqual(beforeChange), "An incorrect current password leaves the archive intact");
            open.ChangeProfilePassword(newPassword, changedPassword);
        }
        using (var open = EncryptedHistoryStore.OpenProtectedProfile(profileData, recoveryKey, recovery: true))
            Check(open.TakeInitialArchive()!.Entries.Count == 1, "Changing the password in an open profile preserves its recovery key");
        bool oldRejected = false;
        try { using var rejected = EncryptedHistoryStore.OpenProtectedProfile(profileData, shortPassword); }
        catch (AuthenticationTagMismatchException) { oldRejected = true; }
        Check(oldRejected, "The old password is rejected after recovery");

        var bypass = Path.Combine(profileRoot, "Unprotected");
        Directory.CreateDirectory(bypass);
        using (var history = new MemoryHistoryStore())
        using (var persistence = ProfilePersistence(history, bypass))
        {
            persistence.Configure(new());
            Check(history.Entries.Count == 0 && history.Collections.Count == 0, "The separate password-free profile starts empty");
            history.Add(new(2, null, new Dictionary<string, byte[]> { ["UnicodeText"] = Encoding.Unicode.GetBytes("plain fixture\0") }));
            await persistence.FlushAsync();
        }
        using (var history = new MemoryHistoryStore())
        using (var persistence = ProfilePersistence(history, bypass))
        {
            persistence.Configure(new());
            Check(history.Entries.Single().Text == "plain fixture", "The password-free history persists separately");
        }
        using (var history = new MemoryHistoryStore())
        using (var persistence = ProfilePersistence(history, profileRoot, EncryptedHistoryStore.OpenProtectedProfile(profileData, changedPassword)))
        {
            persistence.Configure(new());
            Check(history.Entries.Single().Text == text && history.Entries.Single().IsPinned && history.Collections.Single().Name == collection,
                "The recovered profile retains content, pin and collections without the password-free entry");
        }
        var restore = Directory.CreateTempSubdirectory("Lethen-optional-backup-").FullName;
        File.Copy(backup, Path.Combine(restore, "history.db"));
        using (var restored = EncryptedHistoryStore.OpenProtectedProfile(restore, shortPassword))
            Check(restored.TakeInitialArchive()!.Entries.Count == 1, "An encrypted backup reopens in a separate location with its original password");
        var setupDialog = new HistoryUnlockWindow(app.Text, profileData, (_, _) => throw new InvalidOperationException());
        var setupPanel = (StackPanel)setupDialog.Content;
        var setupActions = setupPanel.Children.OfType<StackPanel>().Last();
        var createButton = setupActions.Children.OfType<Button>().Single();
        Check(!createButton.IsEnabled, "Protection cannot continue until the recovery key is saved");
        bool refusedOverwrite = false;
        try { setupDialog.SaveRecoveryKey(backup); }
        catch (IOException) { refusedOverwrite = true; }
        Check(refusedOverwrite && !createButton.IsEnabled, "Failing to save the key does not enable protection");
        var keyPath = Path.Combine(profileRoot, "synthetic-key.txt");
        setupDialog.SaveRecoveryKey(keyPath);
        Check(createButton.IsEnabled && File.ReadAllText(keyPath).Trim().Length == 64, "Saving the key enables protection");
        var secondKeyPath = Path.Combine(profileRoot, "second-synthetic-key.txt");
        setupDialog.SaveRecoveryKey(secondKeyPath);
        var nextSetup = new HistoryUnlockWindow(app.Text, profileData, (_, _) => throw new InvalidOperationException());
        var nextKeyPath = Path.Combine(profileRoot, "next-synthetic-key.txt");
        nextSetup.SaveRecoveryKey(nextKeyPath);
        Check(File.ReadAllText(keyPath) == File.ReadAllText(secondKeyPath) && File.ReadAllText(keyPath) != File.ReadAllText(nextKeyPath),
            "Saving again in one setup keeps the key, and a new setup generates its own key");
        nextSetup.SaveRecoveryKey(secondKeyPath, overwrite: true);
        Check(File.ReadAllText(nextKeyPath) == File.ReadAllText(secondKeyPath),
            "Confirmed replacement updates the selected key file");
        nextSetup.Close();
        var passwordField = setupPanel.Children.OfType<StackPanel>().First().Children.OfType<Grid>().First();
        var masked = passwordField.Children.OfType<PasswordBox>().Single();
        var visible = passwordField.Children.OfType<TextBox>().Single();
        var eye = passwordField.Children.OfType<Button>().Single();
        masked.ApplyTemplate(); visible.ApplyTemplate();
        Check(masked.Height == visible.Height && masked.Padding == visible.Padding &&
            masked.BorderThickness == visible.BorderThickness && Equals(masked.Background, visible.Background) &&
            Equals(masked.BorderBrush, visible.BorderBrush) && Equals(masked.Style, masked.FindResource("DialogPasswordBox")) &&
            masked.Template.FindName("PART_ContentHost", masked) is ScrollViewer,
            "Masked and revealed fields share the dialog field dimensions and palette");
        masked.Password = shortPassword;
        eye.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(visible.Visibility == Visibility.Visible && visible.Text == shortPassword && masked.Password.Length == 0,
            "The eye reveals the typed password");
        visible.Text = newPassword;
        eye.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(visible.Visibility == Visibility.Collapsed && visible.Text.Length == 0 && masked.Password == newPassword,
            "The eye masks the edited password and clears the plain field");
        setupDialog.Close();
        var bypassDialog = new HistoryUnlockWindow(app.Text, profileData);
        bool footerFits = false, capsMatches = false;
        bypassDialog.Loaded += (_, _) => bypassDialog.Dispatcher.BeginInvoke(() =>
        {
            var panel = (StackPanel)bypassDialog.Content;
            var actions = panel.Children.OfType<UniformGrid>().Single();
            var buttons = actions.Children.OfType<Button>().ToArray();
            var positions = buttons.Select(button => button.TranslatePoint(new Point(0, 0), panel)).ToArray();
            footerFits = buttons.Length == 3 && Math.Abs(positions[0].X) < 1 &&
                Math.Abs(positions[2].X + buttons[2].ActualWidth - panel.ActualWidth) < 1 &&
                Math.Abs(buttons[0].ActualWidth - buttons[2].ActualWidth) < 1 && Math.Abs(buttons[1].ActualWidth - buttons[2].ActualWidth) < 1 &&
                Math.Abs(positions[1].X - positions[0].X - buttons[0].ActualWidth - 8) < 1 &&
                Math.Abs(positions[2].X - positions[1].X - buttons[1].ActualWidth - 8) < 1 &&
                positions.Select(point => point.Y).Distinct().Count() == 1;
            var capsHint = panel.Children.OfType<StackPanel>().First().Children.OfType<TextBlock>()
                .Single(block => block.Text == app.Text["EncryptionCapsLock"]);
            capsMatches = (capsHint.Visibility == Visibility.Visible) ==
                System.Windows.Input.Keyboard.IsKeyToggled(System.Windows.Input.Key.CapsLock);
            var bypassButton = buttons.Single(button => Equals(button.Content, app.Text["EncryptionPlain"]));
            bypassButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        });
        Check(bypassDialog.ShowDialog() == true && bypassDialog.UsePlainProfile && bypassDialog.Store is null,
            "The WPF password-free button closes the prompt without opening the encrypted store");
        Check(footerFits, "The three sign-in actions fit on a single row");
        Check(capsMatches, "The Caps Lock hint matches the current keyboard state");

        var recoveryDialog = new HistoryUnlockWindow(app.Text, profileData);
        bool onlyRecoveryActions = false, tabMovesToConfirmation = false;
        recoveryDialog.Loaded += (_, _) => recoveryDialog.Dispatcher.BeginInvoke(() =>
        {
            var content = (StackPanel)recoveryDialog.Content;
            var actions = content.Children.OfType<UniformGrid>().Single();
            var recover = actions.Children.OfType<Button>().Single(button => Equals(button.Content, app.Text["EncryptionRecover"]));
            recover.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            recoveryDialog.UpdateLayout();
            onlyRecoveryActions = actions.Children.OfType<Button>().Where(button => button.IsVisible)
                .Select(button => button.Content).SequenceEqual(new object[] { app.Text["EncryptionResetPassword"], app.Text["EncryptionPlain"] });
            var fields = content.Children.OfType<StackPanel>().First().Children.OfType<Grid>()
                .Select(field => field.Children.OfType<PasswordBox>().Single()).ToArray();
            fields[0].Focus();
            fields[0].MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.Next));
            tabMovesToConfirmation = fields[1].IsKeyboardFocused;
            recoveryDialog.Close();
        });
        recoveryDialog.ShowDialog();
        Check(onlyRecoveryActions, "Recovery shows only reset and password-free actions");
        Check(tabMovesToConfirmation, "Tab moves from the new password directly to confirmation");

        var catalog = new ProfileCatalog(profileRoot, app.Text);
        string versionRoot = Directory.CreateTempSubdirectory("Lethen-release-profile-").FullName;
        Check(ProfileCatalog.ResolveRoot(versionRoot) == versionRoot, "A clean release uses the portable directory");
        string versionTrial = Directory.CreateDirectory(Path.Combine(versionRoot, "ProtectionTestProfile")).FullName;
        Check(ProfileCatalog.ResolveRoot(versionRoot) == versionTrial, "Updating a trial installation keeps its profiles in place");
        Directory.CreateDirectory(Path.Combine(versionRoot, "Data"));
        Check(ProfileCatalog.ResolveRoot(versionRoot) == versionRoot, "A published installation keeps its portable data when a trial folder is also present");
        Check(catalog.List().Single().IsProtected && catalog.List()[0].Directory == profileRoot,
            "The existing main profile remains discoverable in place");
        var workProfile = catalog.NewProfile("Work fixture");
        string workPassword = "w";
        catalog.Register(workProfile, location =>
        {
            Directory.CreateDirectory(location);
            using var store = EncryptedHistoryStore.ProtectProfile(location, new(HistoryArchive.CurrentSchemaVersion, [], []),
                workPassword, EncryptedHistoryStore.NewRecoveryKey());
        });
        var personalProfile = catalog.NewProfile("Personal fixture");
        catalog.Register(personalProfile);
        using (var history = new MemoryHistoryStore())
        using (var persistence = ProfilePersistence(history, personalProfile.Directory))
        {
            persistence.Configure(new());
            Check(history.Entries.Count == 0 && !persistence.IsProtected, "A new ordinary profile is empty and has no password");
            history.Add(new(1, null, new Dictionary<string, byte[]> { ["UnicodeText"] = Encoding.Unicode.GetBytes("personal only\0") }));
        }
        var matchingProfile = catalog.OpenByPassword(workPassword.ToCharArray());
        using (var matchedStore = matchingProfile.Store)
            Check(matchingProfile.Profile == workProfile && matchedStore!.TakeInitialArchive()!.Entries.Count == 0,
                "Password-only sign-in opens the matching profile without importing personal history");
        Check(catalog.OpenByPassword("wrong".ToCharArray()).Profile is null && !catalog.CanCreate("work fixture"),
            "Unknown passwords and duplicate profile names are rejected");
        var copiedRoot = Directory.CreateTempSubdirectory("Lethen-profile-portability-").FullName;
        var relative = Path.GetRelativePath(profileRoot, workProfile.Directory);
        foreach (string source in Directory.EnumerateFiles(workProfile.Directory,"*",SearchOption.AllDirectories))
        {
            string target = Path.Combine(copiedRoot, Path.GetRelativePath(profileRoot,source));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source,target);
        }
        var copied = new ProfileCatalog(copiedRoot, app.Text).OpenByPassword(workPassword.ToCharArray());
        using (copied.Store)
            Check(copied.Profile?.Directory == Path.Combine(copiedRoot,relative), "A profile copied to a new portable root opens with the same password");
        var duplicate = catalog.NewProfile("Same password fixture");
        catalog.Register(duplicate, location =>
        {
            Directory.CreateDirectory(location);
            using var store = EncryptedHistoryStore.ProtectProfile(location, new(HistoryArchive.CurrentSchemaVersion, [], []),
                workPassword, EncryptedHistoryStore.NewRecoveryKey());
        });
        bool ambiguous = false;
        try { using var result = catalog.OpenByPassword(workPassword.ToCharArray()).Store; }
        catch (AmbiguousProfilePasswordException) { ambiguous = true; }
        Check(ambiguous, "Password-only sign-in never picks an arbitrary profile when passwords match");

        Check(!catalog.CanRename(profileRoot,workProfile.Name) && !catalog.CanRename(catalog.Unprotected.Directory,"Guest fixture"),
            "Renaming protects existing profile names and the reserved password-free profile");
        var mainBytes = File.ReadAllBytes(profileFile);
        catalog.Rename(profileRoot, "Renamed main fixture");
        var reopenedCatalog = new ProfileCatalog(profileRoot, app.Text);
        Check(reopenedCatalog.Main.Name == "Renamed main fixture" && reopenedCatalog.Main.Directory == profileRoot &&
            mainBytes.SequenceEqual(File.ReadAllBytes(profileFile)), "Renaming the main profile keeps the original database in place");
        catalog.Rename(workProfile.Directory, "Renamed work fixture");
        Check(reopenedCatalog.List().Any(item => item.Name == "Renamed work fixture" && item.Directory == workProfile.Directory && item.IsProtected),
            "Renaming a protected named profile persists without moving its database");

        string replacementKey = EncryptedHistoryStore.NewRecoveryKey();
        using (var open = EncryptedHistoryStore.OpenProtectedProfile(profileData, changedPassword))
        {
            bool rejectedInvalidReplacement = false;
            try { open.ChangeProfilePassword(changedPassword, changedPassword, "invalid"); }
            catch (FormatException) { rejectedInvalidReplacement = true; }
            Check(rejectedInvalidReplacement && File.ReadAllBytes(profileFile).SequenceEqual(mainBytes),
                "A failed recovery-key rotation leaves both credentials intact");
            open.ChangeProfilePassword(changedPassword, changedPassword, replacementKey);
        }
        bool oldKeyRejected = false;
        try { using var rejected = EncryptedHistoryStore.OpenProtectedProfile(profileData, recoveryKey, recovery: true); }
        catch (AuthenticationTagMismatchException) { oldKeyRejected = true; }
        using (var open = EncryptedHistoryStore.OpenProtectedProfile(profileData, replacementKey, recovery: true))
            Check(oldKeyRejected && open.TakeInitialArchive()!.Entries.Count == 1,
                "Replacing the recovery key invalidates the old key for the live database and preserves history");
        Check(!mainBytes.AsSpan(8,12).SequenceEqual(File.ReadAllBytes(profileFile).AsSpan(8,12)),
            "Replacing the recovery key re-encrypts history with a new nonce");
        using (var previousBackup = EncryptedHistoryStore.OpenProtectedProfile(restore, recoveryKey, recovery: true))
            Check(previousBackup.TakeInitialArchive()!.Entries.Count == 1, "An older backup retains the recovery key it was created with");

        var profilesBeforeDelete = catalog.List();
        var plainProfiles = catalog.WithoutPassword(profilesBeforeDelete);
        Check(plainProfiles.Single().Directory == personalProfile.Directory &&
            catalog.LoginProfiles(profilesBeforeDelete, plainProfiles).All(p => p.Directory != bypass),
            "An ordinary profile satisfies password-free login without showing the separate fallback");
        var keptGuestDatabase = Path.Combine(bypass, "Data", "history.db");
        Check(File.Exists(keptGuestDatabase) && catalog.ManageableProfiles().Any(p => p.Directory == bypass),
            "The hidden fallback keeps its history and remains available for explicit deletion");
        var deletePicker = new ProfilePickerWindow(app.Text, catalog.ManageableProfiles(), forDeletion: true);
        var deleteContent = (StackPanel)deletePicker.Content;
        Check(deleteContent.Children.OfType<ComboBox>().Single().SelectedIndex == -1 &&
            !deleteContent.Children.OfType<DockPanel>().Single().Children.OfType<Button>().Single().IsEnabled,
            "Profile deletion requires explicit selection");
        deletePicker.Close();
        bool refusedUnregistered = false;
        try { catalog.Delete(new LocalProfile("Unregistered", restore)); }
        catch (InvalidOperationException) { refusedUnregistered = true; }
        Check(refusedUnregistered && File.Exists(Path.Combine(restore, "history.db")), "An unregistered directory is never deleted");

        catalog.Delete(personalProfile);
        var protectedOnly = catalog.List();
        var fallback = catalog.WithoutPassword(protectedOnly);
        Check(!Directory.Exists(personalProfile.Directory) && fallback.Single().Directory == bypass &&
            catalog.LoginProfiles(protectedOnly, fallback).Count == protectedOnly.Count + 1 && File.Exists(keptGuestDatabase),
            "Removing the last ordinary profile deletes its records and makes the existing fallback available");
        var workDatabase = Path.Combine(workProfile.DataDirectory, "history.db");
        var workBytes = File.ReadAllBytes(workDatabase);
        catalog.Delete(catalog.Main);
        Check(!File.Exists(profileFile) && catalog.List().All(candidate => candidate.Directory != profileRoot) &&
            File.ReadAllBytes(workDatabase).SequenceEqual(workBytes) && File.Exists(backup),
            "Deleting the original profile removes only its own data and keeps other profiles and external backups");
        catalog.Delete(catalog.Unprotected);
        Check(!File.Exists(keptGuestDatabase) && !Directory.Exists(bypass) &&
            catalog.WithoutPassword(catalog.List()).Single().Directory == bypass,
            "Deleting the fallback clears its history and a later password-free login can start fresh");
        foreach (var remaining in catalog.List()) catalog.Delete(remaining);
        Check(catalog.List().Count == 0 && catalog.LoginProfiles([],catalog.WithoutPassword([])).Single().Directory == bypass,
            "Deleting all ordinary profiles still leaves a way to enter the application without a password");
        Console.WriteLine($"ENCRYPTED_HISTORY_RESULT {checks} checks passed; temporary fixtures only");
    }
}
