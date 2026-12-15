using Elevate.Core.Models;

namespace Elevate.App.ViewModels;

public enum PanelBlockKind { Approvals, ActiveNow, EmptyCard, Eligible, BrowseAll, SelectRoles, SearchAllTenants }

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
                AddApprovals(blocks, null);
                // Active access by account and tenant, then the requests on their way; a search filters both in place.
                if (ActiveAccessGroups.Sum(g => g.Rows.Count) + RequestRows.Count is > 0 and var held)
                {
                    blocks.Add(new PanelBlock(PanelBlockKind.ActiveNow, held));
                }

                if (blocks.Count == 0) blocks.Add(new PanelBlock(PanelBlockKind.EmptyCard));
                blocks.Add(new PanelBlock(PanelBlockKind.BrowseAll, Roles.Values.Sum(r => r.Count), State.Tenants.Count));
                break;
            case PanelContent.RoleList:
            {
                var idle = HomeIsEmpty && !IsFiltering;
                if (idle)
                {
                    blocks.Add(new PanelBlock(PanelBlockKind.EmptyCard));
                }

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
                // What is active here is a row of the list itself, in its eligibility's place.
                AddApprovals(blocks, t.Key);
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

    private void AddApprovals(List<PanelBlock> blocks, TenantKey? tenant)
    {
        if (ApprovalsIn(tenant).Count is > 0 and var approvals)
        {
            blocks.Add(new PanelBlock(PanelBlockKind.Approvals, approvals));
        }
    }
}
