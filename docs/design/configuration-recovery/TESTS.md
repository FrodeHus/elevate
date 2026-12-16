# Acceptance and interoperability

Run on supported macOS and Windows hosts with isolated stores. Exercise Swift package tests and the app test scheme, then Windows dotnet test Elevate.sln. Require real platform evidence before claiming parity. See RESET.md for additional cleanup tests.

| Case | Expected |
|---|---|
| Import contract/sample.json | 1 disconnected account, 1 tracked tenant, 2 manually configured Contributor roles on distinct subscriptions, 1 personal profile, 1 favorite. The five-entry profile preserves all four scope kinds. Explicit custom client review required. |
| Import contract/sample.elevate | Password in CONTRACT.md. Decryption yields the exact sample.json bytes. Test precomposed and decomposed å. Another password, changed tag, nonce or ciphertext fails before preview. |
| Native round trip | Export both file types on each platform. Read each on both platforms. Compare allowed values and exact scopes after normalizing timestamps and platform. Two encrypted writes differ in salt, nonce and ciphertext. |
| Reject fixtures | reject-token.json and reject-history.json fail schema validation. reject-broken-reference.json passes schema but fails the tenant reference check. No writes, sign-in or network activity. |
| Invalid input | Reject unsupported version, duplicate property, malformed Base64, oversize, excessive nesting, extra nested fields, URL instead of resource scope and unknown method. Preserve existing state. |
| Seed sentinel secrets | Seed fake tokens, previous justifications, cached errors, old durations, managed client IDs, usage and package history. Inspect plaintext and decrypted files, logs, temporary output and clipboard. None may contain sentinels. |
| Reimport and conflicts | Repeat a standard import without duplication. Exercise same name with different subscription, same UUID with changed entries, keep, rename, replace, managed overlap and exceeded pin limits. No scope swaps or partial profiles. |
| Identity mismatch | Two users share a tenant. One UPN changes. Wrong signed-in home identity cannot claim saved relationships. Correct identity resolves only eligible scopes. No automatic activation. |
| Registration and policy | Test all five wire methods, missing default, changed managed policy during review, disallowed tenant, unknown client and manual discovery. No change to working sessions or system-wide defaults. |
| Atomicity | Cancel at each step, simulate disk full, delayed saves, process exit between writes and policy refresh before commit. Restore original state or complete the confirmed plan exactly once. |
| Reset integration | Export from review and cancel reset. Then reset with an external export present. External file survives. Import from onboarding. Disconnected accounts remain gated across restart. Verify legacy migration and local journals cannot restore deleted data. |
| Accessibility | Test 516 × 420, 630 × 650, 900 wide, light and dark, keyboard-only, large text, screen readers, long tenant IDs and forced colors. Escape never commits. Enter on Cancel cannot reset. |

Record which OS, app build, fixture and route were used. Include before/after inventory counts and sanitized error categories only. Do not attach real customer exports to issues or test reports.
