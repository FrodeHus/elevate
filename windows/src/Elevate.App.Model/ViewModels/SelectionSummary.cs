namespace Elevate.App.ViewModels;

/// <summary>
/// Where one checked role stands. Saving a profile takes all but <see cref="Unavailable"/>;
/// activating takes <see cref="Ready"/> and <see cref="Retry"/> and leaves the rest as they are.
/// </summary>
public enum SelectionState
{
    Ready,
    Retry,
    Active,
    Scheduled,
    PendingApproval,
    Provisioning,
    Unavailable,
}

public static class SelectionStateExtensions
{
    public static bool Activates(this SelectionState state) => state is SelectionState.Ready or SelectionState.Retry;

    /// <summary>What the review page says on the row.</summary>
    public static string Label(this SelectionState state) => state switch
    {
        SelectionState.Ready => "Ready",
        SelectionState.Retry => "Failed · will retry",
        SelectionState.Active => "Active",
        SelectionState.Scheduled => "Scheduled",
        SelectionState.PendingApproval => "Pending approval",
        SelectionState.Provisioning => "Provisioning",
        _ => "No longer available",
    };
}

/// <summary>
/// The bulk selection in numbers: what is checked, how much of it is out of view (in another
/// tenant, or kept out by the search and filters), and what a bulk activation would act on or skip.
/// </summary>
/// <param name="Hidden">Checked but not listed right now, for either reason.</param>
/// <param name="Waiting">Scheduled, pending approval or provisioning.</param>
/// <param name="Elsewhere">The part of <paramref name="Hidden"/> that sits in a tenant other than the one shown.</param>
public readonly record struct SelectionSummary(
    int Selected, int Hidden, int Ready, int Active = 0, int Waiting = 0, int Unavailable = 0, int Elsewhere = 0)
{
    public string Text
    {
        get
        {
            if (Selected == 0)
            {
                return "Nothing selected";
            }

            List<string> parts = [$"{Selected} selected", $"{Ready} ready to activate"];
            if (Active > 0) parts.Add($"{Active} already active");
            if (Waiting > 0) parts.Add($"{Waiting} scheduled or pending");
            if (Unavailable > 0) parts.Add($"{Unavailable} unavailable");
            return string.Join(" · ", parts);
        }
    }

    /// <summary>Checked roles the list is not showing, each counted once. Null when all of them are in view.</summary>
    public string? OffscreenText
    {
        get
        {
            List<string> parts = [];
            if (Elsewhere > 0) parts.Add($"{Elsewhere} selected in {(Elsewhere == Hidden && Elsewhere == 1 ? "another tenant" : "other tenants")}");
            if (Hidden - Elsewhere > 0) parts.Add($"{Hidden - Elsewhere} hidden by search or filters");
            return parts.Count == 0 ? null : string.Join(" · ", parts);
        }
    }
}
