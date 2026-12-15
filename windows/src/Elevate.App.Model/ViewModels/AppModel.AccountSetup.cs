using Elevate.App.Services;
using Elevate.Core.Models;

namespace Elevate.App.ViewModels;

/// <summary>
/// What is typed on the Add account page. Held by the model: the flyout hides while the sign-in
/// picker or browser has focus, and must come back to the same page with the same input.
/// </summary>
public sealed class AddAccountDraft
{
    public AddAccountScreen Screen { get; set; }

    // Kept apart so an id typed for one kind of registration never reaches the other.
    public string CustomClientId { get; set; } = string.Empty;

    public string PinnedClientId { get; set; } = string.Empty;

    public string? Error { get; set; }

    /// <summary>The method whose sign-in an administrator has yet to approve: shown apart from other failures.</summary>
    public SignInMethod? ConsentNeeded { get; set; }

    public bool Working { get; set; }
}

/// <summary>What is chosen on an account's App registration page.</summary>
public sealed class RegistrationDraft(string identityId)
{
    public string IdentityId { get; } = identityId;

    /// <summary>Follow the Settings registration, or one of the account's own.</summary>
    public bool UsePinned { get; set; }

    public string ClientId { get; set; } = string.Empty;

    public string? Error { get; set; }

    public bool Working { get; set; }
}

/// <summary>Add account and an account's registration, as pages of Settings → Accounts. Port of <c>AppModel+AccountSetup.swift</c>.</summary>
public sealed partial class AppModel
{
    /// <summary>Settings → Accounts → Add account, with what is typed there.</summary>
    public AddAccountDraft? AddAccountDraft { get; private set; }

    /// <summary>An account's App registration page, with what is chosen there.</summary>
    public RegistrationDraft? RegistrationDraft { get; private set; }

    /// <summary>Opens Add account in Settings. Opened from outside Settings, backing out returns there.</summary>
    public void OpenAddAccount(SignInMethod? preselected = null)
    {
        var fromOutside = !_showingSettings;
        OpenSettings(SettingsSection.Accounts);
        if (AddAccountDraft is { Working: true })
        {
            // A sign-in already in flight keeps its page: opening again shows it rather than starting over.
            _accountPageReturnsToCaller = fromOutside;
            Touch();
            return;
        }

        var draft = new AddAccountDraft
        {
            Screen = AddAccountRoutes.Initial(preselected),
            CustomClientId = RememberedCustomClientId,
            PinnedClientId = RememberedPinnedClientId,
        };
        if (draft.Screen == AddAccountScreen.Pinned && preselected?.PinnedClientId is { } pin)
        {
            draft.PinnedClientId = pin;
        }

        AddAccountDraft = draft;
        _accountPageReturnsToCaller = fromOutside;
        Touch();
    }

    /// <summary>Leaves the page; never while a sign-in is in flight.</summary>
    public void CloseAddAccount()
    {
        if (AddAccountDraft is null or { Working: true })
        {
            return;
        }

        AddAccountDraft = null;
        if (_accountPageReturnsToCaller)
        {
            CloseSettings();
        }

        Touch();
    }

    /// <summary>Moves to another Add account page; drafts stay as typed.</summary>
    public void GoAddAccount(AddAccountScreen screen)
    {
        if (AddAccountDraft is not { Working: false } draft)
        {
            return;
        }

        draft.Screen = screen;
        draft.Error = null;
        draft.ConsentNeeded = null;
        Touch();
    }

    /// <summary>One Back step: the previous Add account page, then out.</summary>
    public void AddAccountBack()
    {
        if (AddAccountDraft is not { Working: false } draft)
        {
            return;
        }

        if (AddAccountRoutes.Back(draft.Screen) is { } back)
        {
            GoAddAccount(back);
        }
        else
        {
            CloseAddAccount();
        }
    }

    /// <summary>
    /// Signs the account in. The page closes on success; a failure or a cancelled sign-in stays on
    /// the page with what was typed. Never retried on its own.
    /// </summary>
    public async Task SubmitAddAccountAsync(SignInMethod method)
    {
        // Availability is AddAccountAsync's to check: it says why on the page.
        if (AddAccountDraft is not { Working: false } draft)
        {
            return;
        }

        draft.Working = true;
        draft.Error = null;
        draft.ConsentNeeded = null;
        Touch();
        var previousNotice = Notice;
        bool added;
        try
        {
            // The model rechecks policy and availability itself and never substitutes a method.
            added = await AddAccountAsync(method).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is PimException or InvalidOperationException or OperationCanceledException)
        {
            added = false;
            Notice = ex.Message;
        }

        draft.Working = false;
        if (AddAccountDraft != draft)
        {
            return;   // Settings was closed meanwhile: nothing to report on
        }

        if (added)
        {
            CloseAddAccount();
            return;
        }

        // Consent is told apart from other failures: a sign-in nobody approved is not "no roles".
        if (Notice == new PimException(PimErrorKind.ConsentRequired).UserMessage)
        {
            draft.ConsentNeeded = method;
        }
        else
        {
            draft.Error = Notice ?? "Sign-in did not complete";
        }

        Notice = previousNotice;
        Touch();
    }

    /// <summary>
    /// Whether Add account or an account's App registration is what Settings shows: only then does a
    /// hiding flyout keep Settings for the sign-in to come back to.
    /// </summary>
    public bool AccountSetupOnScreen =>
        _showingSettings && SettingsSection == SettingsSection.Accounts
        && (_accountPage is null ? AddAccountDraft is not null
            : _accountPage is AccountPage.Registration r && RegistrationDraft?.IdentityId == r.IdentityId);

    /// <summary>Opens an account's App registration page.</summary>
    public void OpenRegistrationChange(string identityId)
    {
        if (RegistrationDraft is { Working: true } busy)
        {
            // A switch already in flight keeps its page: opening any account's registration shows that one.
            OpenAccountPage(new AccountPage.Registration(busy.IdentityId));
            return;
        }

        var identity = Identity(identityId);
        OpenAccountPage(new AccountPage.Registration(identityId));   // first: opening Settings clears drafts
        RegistrationDraft = new RegistrationDraft(identityId)
        {
            ClientId = identity?.SignInMethod.PinnedClientId ?? RememberedPinnedClientId,
            // An account already on a registration of its own opens on that one; otherwise Settings,
            // unless it is the unreachable choice.
            UsePinned = CanPin && (identity?.SignInMethod.IsPinned == true || !IsAvailable(SignInMethod.OwnApp)),
        };
        Touch();
    }

    /// <summary>
    /// Signs the account in with the chosen registration and saves the switch only if the same
    /// account signed in. The page closes on success; otherwise it stays with the reason.
    /// </summary>
    public async Task SubmitRegistrationChangeAsync(SignInMethod target)
    {
        if (RegistrationDraft is not { Working: false } draft || Identity(draft.IdentityId) is not { } identity)
        {
            return;
        }

        draft.Working = true;
        draft.Error = null;
        Touch();
        var previousNotice = Notice;
        bool changed;
        try
        {
            changed = await ChangeSignInRegistrationAsync(identity, target).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is PimException or InvalidOperationException or OperationCanceledException)
        {
            changed = false;
            Notice = ex.Message;
        }

        draft.Working = false;
        if (RegistrationDraft != draft)
        {
            return;
        }

        if (changed)
        {
            if (AccountPage is AccountPage.Registration r && r.IdentityId == identity.Id)
            {
                CloseAccountPage();
            }
            else
            {
                RegistrationDraft = null;
            }
        }
        else
        {
            draft.Error = Notice ?? "Sign-in did not complete";
            Notice = previousNotice;
        }

        Touch();
    }
}
