using System.Security.AccessControl;
using System.Security.Principal;
using Elevate.Core.Models;
using Elevate.Core.Storage;
using Elevate.Core.Transfer;

namespace Elevate.App.ViewModels;

/// <summary>The page Settings → General shows for Export or Import configuration; None for the usual rows.</summary>
public enum TransferPage { None, Export, Unlock, Review, Conflict, Registration, Result, Failed }

/// <summary>Export configuration while its page is open. Passwords stay in the view's fields, never here.</summary>
public sealed class ExportDraft
{
    public required ExportSummary Summary { get; init; }

    /// <summary>Opened from the reset review: saving or cancelling goes back there.</summary>
    public bool FromReset { get; init; }

    public bool Saving { get; internal set; }

    public string? Error { get; internal set; }
}

/// <summary>Import configuration from one chosen file until Done or Cancel. Nothing is written before Import.</summary>
public sealed class ImportDraft
{
    public required string FileName { get; init; }

    internal byte[] Bytes { get; set; } = [];

    public bool Encrypted { get; init; }

    public ImportPlan? Plan { get; internal set; }

    /// <summary>The file could not be used at all; the page explains which way.</summary>
    public TransferError? Failure { get; internal set; }

    /// <summary>A wrong password, or a failed commit: shown on the page, which stays.</summary>
    public string? Error { get; internal set; }

    /// <summary>The configuration changed under the review, which now shows the rebuilt plan.</summary>
    public bool Updated { get; internal set; }

    public bool Working { get; internal set; }

    /// <summary>The conflict or registration open over the review, as an index into its list.</summary>
    public int Item { get; internal set; }

    internal TransferPage ItemPage { get; set; }

    public ImportResult? Result { get; internal set; }

    public IReadOnlyList<ConnectItem> Connect { get; internal set; } = [];

    public bool FromWelcome { get; init; }
}

/// <summary>
/// Settings → General → Export and Import configuration (package 12). The file format, merge and
/// rollback live in Elevate.Core.Transfer; this part reads the state, runs the slow work off the
/// UI thread, writes once and keeps imported accounts disconnected until they sign in.
/// </summary>
public sealed partial class AppModel
{
    public const string ExportSavedTitle = "Configuration exported";
    public const string ExportSavedHint = "Keep the file and password in separate places.";
    public const string ResetExportSaved = "File saved. Reset still requires confirmation.";
    public const string ExportUnavailable = "Unavailable because saved data can't be read.";
    public const string ExportInsideStorage = "Choose a location outside Elevate's own data folder. Reset removes that folder.";
    public const string ExportFailed = "Couldn't save the file. Try again or choose another location.";
    public const string ImportFailed = "Couldn't import. Your configuration wasn't changed.";
    public const string ImportRolledBack = "An unfinished import was undone. Your previous configuration is back.";
    public const string UnlockFailed = "Couldn't unlock this file. Check the password or choose another copy. No changes were made.";

    /// <summary>The title and text for a file that cannot be imported, worded as on macOS. No content, path or id.</summary>
    public static (string Title, string Text) FailurePage(TransferError error) => error switch
    {
        TransferError.UnsupportedVersion => ("Unsupported file version", "This file was created with a newer version of Elevate. Update Elevate or choose a compatible export. No changes were made."),
        TransferError.TooLarge => ("File too large", "Elevate configuration files are much smaller than this one. Choose another file. No changes were made."),
        TransferError.NotConfiguration => ("Not an Elevate configuration", "This file isn't a configuration exported from Elevate, or it is damaged. Choose another file. No changes were made."),
        TransferError.Locked => ("Couldn't unlock this file", UnlockFailed),
        _ => ("File can't be used", "This file contains details Elevate can't accept, such as an unknown field or a missing reference. Choose another export. No changes were made."),
    };

    private ExportDraft? _export;
    private ImportDraft? _import;

    public ExportDraft? Export => _export;

    public ImportDraft? Import => _import;

    /// <summary>"Configuration exported", under the Data &amp; recovery rows until dismissed.</summary>
    public bool ExportSaved { get; private set; }

    /// <summary>Whether the saved export was encrypted, for the hint under <see cref="ExportSavedTitle"/>.</summary>
    public bool ExportSavedEncrypted { get; private set; }

    /// <summary>Set when an export from the reset review saved; the review says so above Cancel.</summary>
    public bool ResetExportSavedShown { get; private set; }

    /// <summary>An export or import is writing or reading: Clear cache and Reset wait.</summary>
    public bool TransferBusy => _export is { Saving: true } || _import is { Working: true };

    /// <summary>What General shows. Only while Settings → General is on screen, like the reset review.</summary>
    public TransferPage TransferPage
    {
        get
        {
            if (!(PanelContent is PanelContent.Settings && SettingsSection == SettingsSection.General))
            {
                return TransferPage.None;
            }

            if (_export is not null)
            {
                return TransferPage.Export;
            }

            return _import switch
            {
                null => TransferPage.None,
                { Failure: not null } => TransferPage.Failed,
                { Result: not null } => TransferPage.Result,
                { Plan: null } => TransferPage.Unlock,
                { ItemPage: TransferPage.Conflict or TransferPage.Registration } i => i.ItemPage,
                _ => TransferPage.Review,
            };
        }
    }

    /// <summary>Unreadable saved state would export a misleading, partial file.</summary>
    public bool CanExport => IsStateLoaded && !_stateUnreadable && !_resetting;

    // MARK: Export

    private (ConfigurationV1 Config, ExportSummary Summary) BuildExport()
    {
        // The user's own default registration only: never the organization's or the shared app's.
        var personal = Settings.IsClientIdManaged || UsesSharedApp ? null : Settings.ClientId;
        return ConfigurationExport.Build(State.Clone(), Settings.HideNotificationDetails, personal, DateTimeOffset.UtcNow);
    }

    /// <summary>Opens the export page from the General row, or from the reset review.</summary>
    public void OpenExport()
    {
        if (!CanExport || TransferBusy || ClearingCache)
        {
            return;
        }

        ExportSummary summary;
        try
        {
            summary = BuildExport().Summary;
        }
        catch (ConfigurationException)
        {
            ExportFailure = ExportUnavailable;
            Touch();
            return;
        }

        ExportFailure = null;
        ExportSaved = false;
        ResetExportSavedShown = false;
        _import = null;
        _export = new ExportDraft { Summary = summary, FromReset = _resetPhase == ResetPhase.Review };
        Touch();
    }

    /// <summary>Why Export could not open, shown under its row.</summary>
    public string? ExportFailure { get; private set; }

    /// <summary>Cancel, Back or Escape: nothing is written. From the reset review, back to it.</summary>
    public void CloseExport()
    {
        if (_export is null or { Saving: true })
        {
            return;
        }

        _export = null;
        Touch();
    }

    /// <summary>
    /// Builds a fresh snapshot, encrypts it when a password is given, and writes it atomically to
    /// <paramref name="path"/> with owner-only access. Success is reported only after the write; a
    /// failure keeps the page for Retry or another location. Never falls back to plaintext.
    /// </summary>
    public async Task<bool> SaveExportAsync(string path, string? password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (_export is not { Saving: false } draft)
        {
            return false;
        }

        if (password is { Length: 0 })
        {
            return false;
        }

        draft.Saving = true;
        draft.Error = null;
        Touch();
        var directory = _store.Directory;
        Exception? failure = null;
        try
        {
            var plaintext = ConfigurationWriter.Write(BuildExport().Config);
            failure = await Task.Run(() =>
            {
                try
                {
                    WriteExport(path, password is null ? plaintext : ConfigurationEnvelope.Encrypt(plaintext, password), directory);
                    return null;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or ArgumentException or NotSupportedException)
                {
                    return e;
                }
            });
        }
        catch (ConfigurationException e)
        {
            failure = e;
        }

        draft.Saving = false;
        if (failure is not null)
        {
            draft.Error = failure is ExportLocationException ? ExportInsideStorage : ExportFailed;
            LogError("Export: the file could not be written");
            Touch();
            return false;
        }

        _export = null;
        if (draft.FromReset && _resetPhase == ResetPhase.Review)
        {
            ResetExportSavedShown = true;
        }
        else
        {
            ExportSaved = true;
            ExportSavedEncrypted = password is not null;
        }

        Touch();
        return true;
    }

    public void DismissExportSaved()
    {
        ExportSaved = false;
        Touch();
    }

    private sealed class ExportLocationException() : IOException("Inside app storage");

    /// <summary>
    /// Temp file beside the destination, owner-only, then a move over it: the destination is either
    /// untouched or complete. The picker already asked about overwriting. Never inside the folder
    /// Reset Elevate deletes, so a customer's export cannot be swept away with it.
    /// </summary>
    internal static void WriteExport(string path, byte[] bytes, string storage)
    {
        var full = Path.GetFullPath(path);
        var owned = Path.TrimEndingDirectorySeparator(Path.GetFullPath(storage)) + Path.DirectorySeparatorChar;
        if (full.StartsWith(owned, StringComparison.OrdinalIgnoreCase))
        {
            throw new ExportLocationException();
        }

        var temp = Path.Combine(Path.GetDirectoryName(full)!, $".{Path.GetFileName(full)}.{Guid.NewGuid():N}.tmp");
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var security = new FileSecurity();
                security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
                security.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.FullControl, AccessControlType.Allow));
                using var stream = new FileInfo(temp).Create(FileMode.CreateNew, FileSystemRights.FullControl, FileShare.None, 4096, FileOptions.WriteThrough, security);
                stream.Write(bytes);
            }
            else
            {
                using var stream = new FileStream(temp, new FileStreamOptions
                {
                    Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None,
                    UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
                });
                stream.Write(bytes);
            }

            File.Move(temp, full, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    // MARK: Import

    /// <summary>
    /// Reads the chosen file off the UI thread: encrypted files wait for a password, plaintext ones
    /// go straight to the review. Nothing is written, signed in or fetched.
    /// </summary>
    public async Task OpenImportFileAsync(string path, bool fromWelcome = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (TransferBusy || ClearingCache || _resetting || !IsStateLoaded)
        {
            return;
        }

        _export = null;
        ExportSaved = false;
        // Treated as untrusted text: control characters out of the shown name.
        var name = new string([.. Path.GetFileName(path).Where(c => !char.IsControl(c))]);
        var draft = new ImportDraft { FileName = name, FromWelcome = fromWelcome || (_import?.FromWelcome ?? false), Working = true };
        _import = draft;
        Touch();
        var (bytes, failure) = await Task.Run(() => ReadBounded(path));
        draft.Working = false;
        if (_import != draft)
        {
            return;
        }

        if (failure is not null)
        {
            draft.Failure = failure;
            LogError($"Import: the file could not be read ({failure})");
            Touch();
            return;
        }

        var encrypted = ConfigurationEnvelope.IsEncrypted(bytes);
        // The extension must agree with what the file declares.
        var extension = Path.GetExtension(path);
        if ((encrypted && extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
            || (!encrypted && extension.Equals(".elevate", StringComparison.OrdinalIgnoreCase)))
        {
            draft.Failure = TransferError.NotConfiguration;
            Touch();
            return;
        }

        _import = new ImportDraft { FileName = name, Bytes = bytes, Encrypted = encrypted, FromWelcome = draft.FromWelcome };
        if (!encrypted)
        {
            await ReadImportAsync(_import, null);
        }

        Touch();
    }

    private static (byte[] Bytes, TransferError? Failure) ReadBounded(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (info.Length > ConfigurationEnvelope.MaxFileBytes)
            {
                return ([], TransferError.TooLarge);
            }

            return (File.ReadAllBytes(path), null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return ([], TransferError.NotConfiguration);
        }
    }

    /// <summary>The password typed on the unlock page. A wrong one keeps the page with one generic error.</summary>
    public Task UnlockImportAsync(string password) =>
        _import is { Encrypted: true, Plan: null, Working: false } draft && password.Length > 0 ? ReadImportAsync(draft, password) : Task.CompletedTask;

    private async Task ReadImportAsync(ImportDraft draft, string? password)
    {
        draft.Working = true;
        draft.Error = null;
        Touch();
        var bytes = draft.Bytes;
        var (config, error) = await Task.Run(() =>
        {
            try
            {
                var plain = password is null ? bytes : ConfigurationEnvelope.Decrypt(bytes, password);
                try
                {
                    return ((ConfigurationV1?)ConfigurationReader.Read(plain), (TransferError?)null);
                }
                finally
                {
                    if (password is not null)
                    {
                        Array.Clear(plain);
                    }
                }
            }
            catch (ConfigurationException e)
            {
                return ((ConfigurationV1?)null, (TransferError?)e.Error);
            }
        });
        draft.Working = false;
        if (_import != draft)
        {
            return;
        }

        if (error == TransferError.Locked)
        {
            draft.Error = UnlockFailed;
            LogError("Import: the file could not be unlocked");
        }
        else if (error is { } failure)
        {
            draft.Failure = failure;
            LogError($"Import: the file could not be read ({failure})");
        }
        else
        {
            draft.Plan = ImportPlan.Build(State, config!, TransferPolicy());
            draft.Bytes = [];
        }

        Touch();
    }

    /// <summary>What this device allows, and a stamp of it so a commit can tell it changed.</summary>
    private ImportPolicy TransferPolicy() => new(
        [.. ManagedProfiles.Select(p => p.Name)],
        IsMethodAllowed,
        IsTenantAllowed,
        Settings.IsClientIdManaged,
        CanPin,
        Settings.ClientId,
        Settings.HideNotificationDetails,
        string.Join("|",
            string.Join(",", ManagedProfiles.Select(p => p.Name)),
            Settings.IsClientIdManaged,
            string.Join(",", (Managed.AllowedSignInMethods ?? new HashSet<SignInMethodKind>()).Order()),
            string.Join(",", (AllowedTenantIds ?? new HashSet<string>()).Order(StringComparer.Ordinal)),
            string.Join(",", PinnedTenantIds)),
        [.. ManagedProfiles.Select(p => p.Id)]);

    /// <summary>Opens the first conflict or registration not yet reviewed, or the given one.</summary>
    public void OpenImportItem(TransferPage page, int index = -1)
    {
        if (_import is not { Plan: { } plan } draft || page is not (TransferPage.Conflict or TransferPage.Registration))
        {
            return;
        }

        var count = page == TransferPage.Conflict ? plan.Conflicts.Count : plan.Registrations.Count;
        if (index < 0)
        {
            index = page == TransferPage.Conflict
                ? Math.Max(0, plan.Conflicts.ToList().FindIndex(c => !c.Reviewed))
                : Math.Max(0, plan.Registrations.ToList().FindIndex(r => !r.Reviewed));
        }

        if (index >= count)
        {
            return;
        }

        draft.ItemPage = page;
        draft.Item = index;
        Touch();
    }

    /// <summary>Continue / Return to review: the choice on the page counts as made; on to the next open one, else the review.</summary>
    public void ContinueImportItem()
    {
        if (_import is not { Plan: { } plan } draft)
        {
            return;
        }

        if (draft.ItemPage == TransferPage.Conflict && draft.Item < plan.Conflicts.Count)
        {
            plan.Conflicts[draft.Item].Reviewed = true;
        }
        else if (draft.ItemPage == TransferPage.Registration && draft.Item < plan.Registrations.Count)
        {
            plan.Registrations[draft.Item].Reviewed = true;
        }

        draft.ItemPage = TransferPage.None;
        Touch();
        ReviewNextImportItem(onlyIfPending: true);
    }

    /// <summary>"Review changes": the next conflict, then the next registration, that is still open.</summary>
    public void ReviewNextImportItem(bool onlyIfPending = false)
    {
        if (_import is not { Plan: { } plan })
        {
            return;
        }

        if (plan.Conflicts.Any(c => !c.Reviewed))
        {
            OpenImportItem(TransferPage.Conflict);
        }
        else if (plan.Registrations.Any(r => !r.Reviewed))
        {
            OpenImportItem(TransferPage.Registration);
        }
        else if (!onlyIfPending)
        {
            Touch();
        }
    }

    /// <summary>Back or Escape on an import page: from an item to the review, otherwise out of the import.</summary>
    public void ImportBack()
    {
        if (_import is null or { Working: true })
        {
            return;
        }

        if (_import.ItemPage != TransferPage.None)
        {
            _import.ItemPage = TransferPage.None;
        }
        else
        {
            _import = null;
        }

        Touch();
    }

    /// <summary>Done on the result page, or Cancel: back to General, or out of Settings when the import began on the welcome page.</summary>
    public void CloseImport()
    {
        if (_import is { Working: true })
        {
            return;
        }

        var fromWelcome = _import?.FromWelcome ?? false;
        _import = null;
        if (fromWelcome)
        {
            CloseSettings();
        }

        Touch();
    }

    /// <summary>
    /// Writes the reviewed plan once. The plan is rebuilt against the current state and policy
    /// first; if anything changed, the new one is shown and nothing is written. The previous state
    /// goes to a journal before any write, so a failed or interrupted import leaves it as it was.
    /// </summary>
    public async Task<bool> CommitImportAsync()
    {
        if (_import is not { Plan: { } plan, Working: false } draft || !plan.CanCommit || ClearingCache || _resetting || IsResetting)
        {
            return false;
        }

        draft.Working = true;
        draft.Error = null;
        Touch();
        try
        {
            // Queued saves land first; this write then carries the newest generation.
            await SavesSettledAsync();
            var policy = TransferPolicy();
            if (!plan.IsCurrent(State, policy))
            {
                draft.Plan = ImportPlan.Build(State, plan.File, policy);
                draft.Updated = true;
                draft.ItemPage = TransferPage.None;
                return false;
            }

            var outcome = plan.Apply(State);
            try
            {
                WriteImport(outcome);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                draft.Error = ImportFailed;
                LogError("Import: the configuration could not be saved");
                return false;
            }

            State = outcome.State;
            foreach (var connect in outcome.Connect)
            {
                SignInNeeded.Add(connect.IdentityId);
            }

            if (outcome.HideNotificationDetails is { } hide)
            {
                Notifier.SetHidesDetails(hide);
                _ = RescheduleNotificationsAsync();
            }

            draft.Result = outcome.Result;
            draft.Connect = outcome.Connect;
            draft.Updated = false;
            return true;
        }
        finally
        {
            draft.Working = false;
            Touch();
        }
    }

    /// <summary>Journal, state, preference, then the journal goes: on any failure the journal puts everything back.</summary>
    private void WriteImport(ImportOutcome outcome)
    {
        var directory = _store.Directory;
        var previousHide = Settings.HideNotificationDetails;
        ImportJournal.Begin(directory, previousHide);
        try
        {
            _saveGeneration += 1;
            _store.Save(outcome.State, _saveGeneration);
            if (outcome.HideNotificationDetails is { } hide)
            {
                Settings.HideNotificationDetails = hide;
            }

            ImportJournal.End(directory);
        }
        catch
        {
            ImportJournal.Recover(directory);
            try
            {
                Settings.HideNotificationDetails = previousHide;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                LogError("Import: notification privacy could not be restored");
            }

            throw;
        }
    }

    /// <summary>At launch, before the state is read: an import cut short is undone.</summary>
    private void RecoverInterruptedImport()
    {
        if (!File.Exists(Path.Combine(_store.Directory, ImportJournal.FileName)))
        {
            return;
        }

        try
        {
            if (ImportJournal.Recover(_store.Directory) is { } hide)
            {
                Settings.HideNotificationDetails = hide;
            }

            Notice = ImportRolledBack;
            LogError("Import: an interrupted import was rolled back");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LogError("Import: an interrupted import could not be rolled back");
        }
    }

    /// <summary>Leaving General or Settings, closing the panel, a reset: drafts and their files are dropped.</summary>
    private void EndTransfer()
    {
        if (TransferBusy)
        {
            return;
        }

        _export = null;
        _import = null;
    }

    /// <summary>
    /// An imported account signed in as itself: it is connected from now on. Called once the
    /// returned home account id and home tenant matched the saved ones.
    /// </summary>
    private void MarkConnected(string identityId)
    {
        var index = State.Identities.FindIndex(i => i.Id == identityId);
        if (index >= 0 && State.Identities[index].Disconnected)
        {
            State.Identities[index] = State.Identities[index] with { State = null };
            Persist();
        }
    }

    /// <summary>Whether a sign-in may claim an imported account: same home id and home tenant, nothing else.</summary>
    private static bool MatchesImported(Identity saved, Identity signedIn) =>
        signedIn.Id == saved.Id
        && (Guid.TryParse(saved.HomeTenantId, out var a) && Guid.TryParse(signedIn.HomeTenantId, out var b)
            ? a == b
            : string.Equals(saved.HomeTenantId, signedIn.HomeTenantId, StringComparison.OrdinalIgnoreCase));
}
