# Requests and approvals

Elevate keeps three kinds of access apart: access you have now, requests you made that are not
access yet, and other people's requests that wait for your decision. This guide covers the last
two: following your own requests, and approving or denying requests as an approver for a role,
a group, an app role or an Azure resource.

> The pictures in this guide are real renders of the app with sample data from a fictional
> organization.

## Three lists under Active access

**Active access** in the sidebar has three lists above its rows, each with its own count:

- **Active** (the default): assignments in effect now.
- **My requests**: your own requests that wait for an approver, a later start or provisioning.
- **To review**: other people's requests that wait for you, including ones Elevate can only
  show and you decide in the portal.

The menu under the lists narrows all three to one account and tenant; **Show all tenants**
returns to everything. The counts follow that choice but not the search field, which filters the
rows in place. The menu bar icon and the tray icon always count every request waiting for you.

**To review** also appears in the sidebar with its count whenever requests wait for you, and a
tenant's own view says how many wait there with a link to them.

![To review: one request from Sam Chen for Exchange Administrator for 2 hours, with its scope, tenant and account, and a Review button](images/tutorials/panel-to-review.png)

Elevate reads requests every time it refreshes: when you open the panel, and every minute while
anything is active. A request you have not seen before produces an **"Approval requested"**
notification; clicking it opens **To review** on that request's account and tenant.

When a list could not be read (offline, a sign-in that expired, a service error), Elevate keeps
showing what it last read, marks it with when that was, and says so above the list. You can open
those requests, but deciding or withdrawing waits for a fresh read: **Refresh** first. Lists that
did read keep working.

## Reviewing a request

Rows in **To review** are oldest first. Each names the requester, the role or group with the
requested duration and type of request, the scope, the tenant and the account that reviews it,
and when it was submitted (**Time unavailable** when the service did not say). When two requests
would read the same, the row also shows the exact path or ID.

There is no Approve or Deny on the row. **Review** opens the request in full, on a page of its
own in the panel. The back arrow or Escape returns to **To review** at the same request; if the
panel closes while you are deciding, it opens on the same page with what you typed.

![The review page: requester, role, scope, deciding account, tenant, request type, duration, submission time and the requester's reason, with Close, Deny… and Approve…](images/tutorials/approve.png)

- The page shows the scope as the service sent it (an Azure request names its subscription
  only when Elevate already knows it from your own roles), the account you decide as, and the
  requester's full reason, which you can select and copy.
- **Approve…** and **Deny…** open the decision. Each starts with an empty reason: Elevate does
  not fill in a reason from an earlier decision. **Deny** needs a reason; **Approve** does not.
- Nothing is sent by pressing Return. Only the **Approve** or **Deny** button decides.

Before sending, Elevate reads the request again. If someone else decided it first, or the
requester withdrew it, the page says **This request is no longer pending.** and nothing is
sent. If the request changed since you opened it, you see it again with what changed before you
decide. A decision cannot be sent twice.

After a decision the page says **Approval submitted** or **Denial submitted**. An approval does
not mean the requester has access yet: a further approval stage, if the policy has one, shows up
in **To review** again on the next read.

If sending fails and Elevate cannot tell whether the decision arrived, it says so and asks you to
refresh before trying again, so a decision is never sent twice by accident.

## Requests you decide in the portal

Elevate decides activation requests. Requests to **extend** or **renew** an assignment, requests
of a type Elevate does not know, and Azure requests without the approval reference Elevate needs,
show **Details** instead of **Review**. The page explains why and opens the Entra admin center or
the Azure Portal, where you open Privileged Identity Management and then **Approve requests**.

Accounts added with the Azure CLI or Azure PowerShell app see Azure resource approvals only,
because Microsoft's apps have no Graph permissions for Entra roles or groups.

## Your own requests

![My requests: a scheduled Owner assignment with Cancel schedule… and a Global Administrator request awaiting approval with Withdraw…](images/tutorials/panel-my-requests.png)

When a role you activate needs approval or starts later, it moves to **My requests** with its
account and tenant. Its row in the role list shows the same state.

- **Withdraw…** on a request that waits for approval asks first, naming the account, tenant,
  role and scope. Elevate checks the request is still waiting before withdrawing it.
- **Cancel schedule…** on a scheduled activation asks the same way. A schedule that has already
  started is never canceled: Elevate says so and leaves it to you to deactivate.
- A request that is being provisioned cannot be withdrawn.

Elevate keeps reading every minute and moves the row to **Active** with a countdown once access
is in effect. To follow access package requests instead, see
[Requesting access packages](access-packages.md); they stay under **Packages → Requested**.

## From the terminal

`elevate approvals` lists the same requests, with an ID for each, and decides them. A denial
needs `--reason`, or asks for one when run interactively. `elevate cancel` withdraws a request or
cancels a schedule after asking; pass `--yes` to skip the question. See [cli/README.md](../cli/README.md).
