using Elevate.Core.Models;

namespace Elevate.App.ViewModels;

/// <summary>
/// <see cref="Approvals"/> is To review's rows; <see cref="Requests"/> My requests'; <see cref="AccessEmpty"/>
/// a list with none, saying why; <see cref="ReviewSummary"/> a tenant's pointer to what waits on the user there.
/// </summary>
public enum PanelBlockKind { Approvals, ActiveNow, Requests, AccessEmpty, ReviewSummary, EmptyCard, Eligible, BrowseAll, SelectRoles, SearchAllTenants }

/// <summary>
/// One block of the main view's list, top to bottom. <paramref name="Count"/> is the block's
/// headline number, <paramref name="Other"/> a second one (tenants for Browse all roles),
/// <paramref name="NoMatches"/> an Eligible block whose filters left nothing.
/// </summary>
public sealed record PanelBlock(PanelBlockKind Kind, int Count = 0, int Other = 0, bool NoMatches = false);

/// <summary>What the main view's list holds for the current content. Port of the macOS Home and role list views.</summary>
public sealed partial class AppModel
{
    public IReadOnlyList<PanelBlock> PanelBlocks(DateTimeOffset now)
    {
        var blocks = new List<PanelBlock>();
        switch (PanelContent)
        {
            case PanelContent.Home:
            {
                // One list at a time, narrowed to the chosen account and tenant; a search filters it in place.
                var count = AccessView switch
                {
                    AccessView.Active => ActiveAccessGroups.Where(g => AccessScope is not { } s || g.Tenant == s).Sum(g => g.Rows.Count),
                    AccessView.Mine => AccessRequestRows.Count,
                    _ => ApprovalsIn(AccessScope).Count,
                };
                if (count > 0)
                {
                    blocks.Add(new PanelBlock(AccessView switch
                    {
                        AccessView.Active => PanelBlockKind.ActiveNow,
                        AccessView.Mine => PanelBlockKind.Requests,
                        _ => PanelBlockKind.Approvals,
                    }, count));
                }
                else
                {
                    blocks.Add(new PanelBlock(PanelBlockKind.AccessEmpty));
                }

                if (AccessView == AccessView.Active)
                {
                    blocks.Add(new PanelBlock(PanelBlockKind.BrowseAll, Roles.Values.Sum(r => r.Count), State.Tenants.Count));
                }

                break;
            }
            case PanelContent.RoleList:
            {
                var idle = HomeIsEmpty && !IsFiltering;
                // No "Nothing active" card here: Active access is its own place in the sidebar.
                var count = BrowseRowCount;
                blocks.Add(new PanelBlock(PanelBlockKind.Eligible, count, NoMatches: IsNarrowing && count == 0));
                if (idle && Profiles.Count == 0 && !SelectMode)
                {
                    blocks.Add(new PanelBlock(PanelBlockKind.SelectRoles));
                }

                break;
            }

            case PanelContent.Tenant t:
            {
                // What is active here is a row of the list itself, in its eligibility's place. What waits
                // on the user here is listed in To review; the page points there.
                if (AllApprovals.Count(r => r.TenantKey == t.Key) is > 0 and var waiting)
                {
                    blocks.Add(new PanelBlock(PanelBlockKind.ReviewSummary, waiting));
                }
                var count = RowCounts(RolesFor(t.Key, PanelTab)).Rows;
                blocks.Add(new PanelBlock(PanelBlockKind.Eligible, count, NoMatches: IsNarrowing && count == 0));
                if (OtherTenantMatchCount is > 0 and var others)
                {
                    blocks.Add(new PanelBlock(PanelBlockKind.SearchAllTenants, others));
                }

                break;
            }

            default:
                break;
        }

        return blocks;
    }

}
