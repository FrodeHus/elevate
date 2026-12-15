using System.CommandLine;
using Elevate.Cli.Infrastructure;
using Elevate.Cli.Rendering;
using Elevate.Cli.Selection;
using Elevate.Cli.Session;
using Elevate.Core.Models;
using Spectre.Console;

namespace Elevate.Cli.Commands;

/// <summary><c>approvals</c>: requests waiting for your decision as an approver.</summary>
public static class ApprovalCommands
{
    public static Command Approvals()
    {
        var command = new Command("approvals", "Requests awaiting your approval. Bare 'approvals' lists them.");
        command.SetAction(async (parse, ct) =>
        {
            var context = CommandContext.From(parse);
            context.RequireSignedIn();
            var session = await context.SessionAsync(ct).ConfigureAwait(false);
            await RoleCommands.RefreshAsync(context, new RoleFilter(), ct).ConfigureAwait(false);
            var now = DateTimeOffset.UtcNow;
            var requests = session.ApprovalsOrdered;
            if (context.Output.Json)
            {
                context.Output.WriteJson(requests.Select(r => Views.Approval(session, r)).ToList());
                return ExitCodes.Ok;
            }

            if (requests.Count == 0)
            {
                context.Output.Plain("Nothing is waiting for your approval.");
            }
            else
            {
                context.Output.Write(Views.ApprovalsTable(session, requests, now));
                context.Output.Note("'elevate approvals approve <id>' or 'elevate approvals deny <id> --reason …'.");
            }

            return ExitCodes.Ok;
        });
        command.Subcommands.Add(Decide("approve", true));
        command.Subcommands.Add(Decide("deny", false));
        return command;
    }

    private static Command Decide(string verb, bool approve)
    {
        var ids = new Argument<string[]>("request") { Description = "Ids from 'elevate approvals', or part of the requester's name.", Arity = ArgumentArity.OneOrMore };
        var reason = new Option<string?>("--reason", "-r") { Description = approve ? "Comment for the requester; optional." : "Reason; required for a denial." };
        var command = new Command(verb, approve ? "Approve requests." : "Deny requests.") { ids, reason };
        command.SetAction(async (parse, ct) =>
        {
            var context = CommandContext.From(parse);
            context.RequireSignedIn();
            var session = await context.SessionAsync(ct).ConfigureAwait(false);
            await RoleCommands.RefreshAsync(context, new RoleFilter(), ct).ConfigureAwait(false);
            var chosen = Resolve(session, parse.GetValue(ids) ?? []);
            // Never prefilled: a comment written for one requester must not reach another.
            var justification = (parse.GetValue(reason) ?? string.Empty).Trim();
            if (!approve && justification.Length == 0 && chosen.Any(r => r.CanDecide))
            {
                if (!context.Output.CanPrompt)
                {
                    throw new CliException("A denial needs --reason.", ExitCodes.Usage);
                }

                justification = context.Output.Stderr.Prompt(new TextPrompt<string>("Reason for denying:")
                    .Validate(text => !string.IsNullOrWhiteSpace(text), "A denial needs a reason.")).Trim();
            }

            var failures = 0;
            var results = new List<object>();
            foreach (var request in chosen)
            {
                var label = $"{request.TargetName} for {request.RequesterName} ({session.TenantName(request.TenantKey)} · {session.AccountName(request.TenantKey.IdentityId)})";
                try
                {
                    var submitted = await context.Output.StatusAsync($"{(approve ? "Approving" : "Denying")} {label}…",
                        () => session.DecideAsync(request, approve, justification, ct)).ConfigureAwait(false);
                    results.Add(new { id = ShortId.For(request), requestId = request.Id, result = submitted ? (approve ? "approvalSubmitted" : "denialSubmitted") : "noLongerPending" });
                    if (context.Output.Json)
                    {
                        continue;
                    }

                    if (!submitted)
                    {
                        context.Output.Plain($"{label}: {ElevateSession.NoLongerPending}");
                    }
                    else if (approve)
                    {
                        context.Output.WriteLine($"[green]Approval submitted[/] for {Markup.Escape(label)}. The requester has access only once every approval stage is complete and the service has provisioned it.");
                    }
                    else
                    {
                        context.Output.WriteLine($"[green]Denial submitted[/] for {Markup.Escape(label)}.");
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    failures += 1;
                    results.Add(new { id = ShortId.For(request), requestId = request.Id, result = "failed", message = ElevateSession.Describe(e) });
                    context.Output.Error($"{label}: {ElevateSession.Describe(e)}");
                }
            }

            if (context.Output.Json)
            {
                context.Output.WriteJson(results);
            }

            return failures == 0 ? ExitCodes.Ok : failures == chosen.Count ? ExitCodes.Failure : ExitCodes.Partial;
        });
        return command;
    }

    /// <summary>
    /// Each term must name exactly one request. A raw id or a name can match the same request under
    /// two accounts, tenants or providers; those are listed for the user to pick, never guessed.
    /// </summary>
    internal static IReadOnlyList<ApprovalRequest> Resolve(ElevateSession session, string[] terms)
    {
        var all = session.ApprovalsOrdered;
        var chosen = new List<ApprovalRequest>();
        foreach (var term in terms.Select(t => t.Trim()).Where(t => t.Length > 0))
        {
            var matches = all.Where(r => ShortId.For(r) == term || r.Id.Equals(term, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 0)
            {
                matches = all.Where(r => r.RequesterName.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
            }

            if (matches.Count == 0)
            {
                throw new CliException($"No pending request matches '{term}'.", ExitCodes.NotFound);
            }

            if (matches.Count > 1)
            {
                var candidates = matches.Select(r =>
                    $"  {ShortId.For(r)}  {r.RequesterName} · {r.TargetName} · {session.TenantName(r.TenantKey)} · {session.AccountName(r.TenantKey.IdentityId)} · "
                    + $"{RoleSelector.KindLabel(r.Kind)} · {r.ActionTitle}{(r.ExactReference is { } exact ? $" · {exact}" : string.Empty)}");
                throw new CliException($"'{term}' matches {matches.Count} requests; use one of these ids:\n{string.Join("\n", candidates)}", ExitCodes.NotFound);
            }

            if (!chosen.Any(r => r.Key == matches[0].Key))
            {
                chosen.Add(matches[0]);
            }
        }

        return chosen;
    }
}
