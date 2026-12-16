# Configuration interchange v1

Use these schemas as the only field allowlist. Do not serialize AppState, preferences domains or authentication objects directly. Reject unknown fields recursively in v1. Changes to this contract require a coordinated version change. Both platforms must read the same v1 files.

- [Plain payload](configuration-v1.schema.json) and [example](sample.json)
- [Encrypted envelope](encrypted-v1.schema.json) and [interoperability vector](sample.elevate)
- Security and compatibility tests: see the Windows and macOS test suites that read these files.

## Contents

| Group | Portable data | Rules |
|---|---|---|
| Header | format, version, exportedAt, platform | RFC 3339 UTC timestamp. macOS or Windows. Treat file claims as unverified. |
| Accounts | Home account identifier, home tenant GUID, UPN hint and sign-in method | Use stable home identity. UPN is descriptive only. No access tokens, refresh tokens, session blobs or passwords. |
| Tenants | Account reference, tenant GUID, display name, automatic or manualRoles discovery | Use the account–tenant pair. Re-resolve guest principal IDs after sign-in. |
| Manual roles | Exact scoped role key and display label | Preserve manual setup as unverified user input. Never treat it as a discovered grant. |
| Profiles | Personal UUID, name, pinned flag and exact role entries | No managed definitions. No standalone favorites array. One pinned personal entry is a favorite. Exclude previous durations, reasons, tickets and usage. |
| Preferences | hideNotificationDetails and personalClientId | Null means absent or managed, never “erase existing.” Do not export policy values. Personal client ID is a proposal only. |

Exclude all other fields. In particular exclude active and pending assignments, approval and package records, role memory, caches, discovery errors, capability flags, telemetry, suggestions, recent paths, sign-in history, keyboard shortcuts, device setup, launch behavior, window state, logs and configuration URLs. No cloud requests during export. When policy supplies the default registration, represent the method as ownApp without copying the managed identifier.

### Roles and identity

A role key is the combination of account ID, tenant ID, scope kind and every identifier below. Retain the full scope string. Never collapse scopes or infer scope from a display name.

| Kind | Required identity |
|---|---|
| entraDirectory | roleDefinitionId and directoryScopeId, preserving root or administrative unit |
| azureResource | roleDefinitionId and full ARM scope including any management group, subscription, resource group or nested resource |
| group | groupId and accessId, distinguishing member and owner |
| appRole | servicePrincipalId and appRoleId |

Use platform-native validated role constructors. Reject malformed or unsupported scopes, absolute URLs, control characters and path traversal. Do not invent a default when scope is missing. Preserve original resource path spelling. Never coalesce ambiguous paths. Only equate IDs under the same canonicalization as the existing provider. An unavailable or ambiguous role stays unresolved.

Map ownApp to the destination default after review. If the file proposes a different personal default, show its ID alongside the destination default. Retain the reviewed ID per new account through the pinnedApp mechanism or defer setup. Map pinnedApp and custom separately with their explicit GUIDs. Resolve azureCLI and azurePowerShell through built-in constants, never supplied endpoints. Do not infer scopes from a saved method. Enforce allowed methods, tenant restrictions, registration locks and current policy before applying changes and again at sign-in.

### Parsing and validation

- Maximum 20 MiB on disk, 10 MiB plaintext and JSON depth 24. Cap total nested role references at 10,000 and each array at its schema limit. Use bounded reads, strict UTF-8, no BOM and no compression. Never resolve remote schema references. Reject duplicate JSON keys before decoding, unsupported versions, invalid dates, missing required properties, invalid GUIDs and unexpected types.
- Enforce constraints in code even without a JSON Schema engine. Validate all cross-references before any changes. Require unique home IDs, tenant pairs, profile IDs, normalized profile names and role keys within each profile. Every tenant must refer to an exported account. Every role must refer to an exported pair. Reject empty profiles. Enforce native length and naming limits. No silent truncation, partial profile reconstruction or unknown-field passthrough.
- Only use files as data. Never accept login URLs, scopes to request, callback addresses, authorization material, executable expressions, remote references or policy sources. Avoid logging content, passwords, UPNs, file paths, client IDs or ciphertext.

### Merge and reconnect

Match accounts on stable home ID and verified home tenant. Never link by email. Conflicting identity metadata requires review. Keep existing authenticated methods and user choices. Use the existing personal profile name comparator. Detect collisions by UUID and by normalized name. Identical canonical definitions with the same name count once even across different UUIDs. Detect name and ID pointing at different targets and allow only Keep or Save as. Replace retains the target UUID, clears stale prefill history and cannot alter active access. A renamed copy receives a fresh UUID. On repeat import detect identical prior copies or explicitly review, never silently multiply them.

Keep existing pins. When exceeding the current four-pin limit, let the user choose which imported entries to pin or skip. Explain if importing unpinned changes a favorite into a personal profile. Never silently remove existing pins. A managed or blocked dependency blocks the affected profile as a whole. Show why. If a privacy preference differs, default to preserving the device value and require explicit opt-in to reduce notification privacy.

Keep new account descriptors disconnected. They cannot trigger silent sign-in, role refresh, activation, profile runs, token lookup, shortcuts or other authenticated actions until a user connects. Verify the returned home ID and home tenant first. Refuse a different identity even with the same UPN. Re-discover tenant principals, live capabilities and eligible scopes under the verified account. Keep missing scopes visibly unresolved and prevent accidental substitution. Respect existing manual-role verification paths and do not fabricate eligibility. Rollback material or recovery journals must contain no tokens, be app-private, short-lived and included in reset cleanup. Never delete external exports.

## Encrypted format

Use .json for plaintext or .elevate for the encrypted envelope. Inspect bounded content, check the declared format and version, and reject mismatched or invalid containers. Never fall back to plaintext after decryption failure.

1. Normalize the passphrase to Unicode NFC. Encode in UTF-8 without trimming or a terminator. Use the same handling for confirmation. Reject empty input. A passphrase is used for this operation only.
2. Generate a fresh 16-byte salt and independent 12-byte nonce using the platform secure RNG for every export. Derive 32 bytes using PBKDF2-HMAC-SHA256 with exactly 600,000 iterations. These are fixed v1 parameters. Never accept attacker-supplied cost factors.
3. Encrypt the exact UTF-8 JSON payload using AES-256-GCM, 16-byte authentication tag and ASCII additional authenticated data `elevate.encrypted/v1` with no newline. Encode salt, nonce, ciphertext and tag separately using canonical standard Base64 with padding where required. The outer envelope carries no identity metadata. Validate lengths before key derivation. Use maintained platform primitives, no custom cipher implementation.
4. Authenticate before parsing any plaintext. Wrong passphrase and tampering share the same failure response. Do not trust a file’s origin merely because the password works. Avoid plaintext temporary files or retained passwords. Run expensive work off the UI thread. Keep protection enabled by default.

The encrypted fixture uses test-only deterministic values. Its password is **Demo only – blå fjord** with an en dash. It decrypts byte-for-byte to sample.json including the trailing LF. The salt is bytes 0 through 15 and the nonce bytes 16 through 27. Never reuse test salt or nonce in production. Randomized production exports will differ.

Design references include [OWASP’s PBKDF2 work factor guidance](https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html#pbkdf2) and [Microsoft’s explicit GCM tag size guidance](https://learn.microsoft.com/en-us/dotnet/fundamentals/syslib-diagnostics/syslib0053). The envelope and limits are proposed Elevate v1 design decisions.
