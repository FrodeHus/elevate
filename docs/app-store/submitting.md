# Publishing Elevate on the Mac App Store, step by step

From nothing to a released app. The listing text, screenshots and review notes these steps
refer to are in [README.md](README.md); the release job and its secrets are in
[releasing.md](../releasing.md#mac-app-store-upload-optional).

Apple moves menus around. The names below are the ones in the Apple Developer site and App
Store Connect at the time of writing; if one is missing, look for the nearest equivalent.

## Before you start

- An Apple Developer Program membership, signed in as the Account Holder or an Admin.
- The Apple ID behind the `APPLE_ID` secret must have access to the team in App Store Connect
  (Users and Access), since the upload signs in with it.
- A Mac with Keychain Access, and the `gh` CLI signed in with permission to set repository
  secrets.

## 1. Check the App ID

1. Open [developer.apple.com/account](https://developer.apple.com/account) → **Certificates,
   Identifiers & Profiles** → **Identifiers**.
2. Find `no.reothor.elevate`. It already exists for the Developer ID release; the Store uses
   the same one. If it is missing, add an **App ID** of type **App**, platform macOS, with
   that explicit bundle ID. No extra capabilities are needed.

## 2. Create the two certificates

Both are created the same way; do the steps twice.

1. In Keychain Access choose **Certificate Assistant → Request a Certificate From a
   Certificate Authority…**, enter your email, pick **Saved to disk**, and save the request.
2. On the developer site open **Certificates** → **+**.
3. First time choose **Apple Distribution**; second time choose **Mac Installer
   Distribution**. Upload the request and download the certificate.
4. Double-click the downloaded file to add it to your login keychain.
5. In Keychain Access → **My Certificates**, right-click the certificate (it must show a
   private key under it) → **Export…** → format `.p12`, and set a password.

You end up with `distribution.p12` and `installer.p12`, each with its own password. In the
keychain the installer one is named "3rd Party Mac Developer Installer".

## 3. Create the provisioning profile

1. On the developer site open **Profiles** → **+**.
2. Under **Distribution** choose **Mac App Store Connect**.
3. Select the App ID `no.reothor.elevate`, then the Apple Distribution certificate from step 2.
4. Name it, for example "Elevate Mac App Store", and download the `.provisionprofile`.

## 4. Add the secrets

Run these from a clone of the repository. Each `gh secret set` without `--body` prompts for
the value, so passwords stay out of your shell history.

```bash
base64 -i distribution.p12 | gh secret set MACOS_STORE_CERT_P12
```

```bash
gh secret set MACOS_STORE_CERT_PASSWORD
```

```bash
base64 -i installer.p12 | gh secret set MACOS_STORE_INSTALLER_CERT_P12
```

```bash
gh secret set MACOS_STORE_INSTALLER_CERT_PASSWORD
```

```bash
base64 -i Elevate_Mac_App_Store.provisionprofile | gh secret set MACOS_STORE_PROVISIONING_PROFILE
```

`APPLE_ID`, `APPLE_TEAM_ID` and `APPLE_APP_PASSWORD` are already set for notarization and are
reused. Delete the `.p12` files afterwards, or keep them somewhere safe.

## 5. Create the app record

1. Open [appstoreconnect.apple.com](https://appstoreconnect.apple.com) → **Apps** → **+** →
   **New App**.
2. Platform **macOS**; name `Elevate` (or the fallback in [README.md](README.md) if it is
   taken); primary language English; bundle ID `no.reothor.elevate`; SKU `elevate-macos`;
   full user access.

## 6. Prepare the demo tenant

The reviewer cannot use the app without an account. Set up the test user described under
**App Review information** in [README.md](README.md): eligible roles, a sign-in method that
needs no phone, and admin consent for the shared Elevate app. A Temporary Access Pass works if
you raise its lifetime first; the README has the steps.

## 7. Upload the first build

Run the **Mac App Store** workflow by hand first (Actions → Mac App Store → *Run workflow*,
mode **validate**): it builds the `Store` configuration, signs it and has Apple validate the
package without uploading, so a secret or signing problem shows up without cutting a release.
When that passes, run it again in **upload** mode, or cut a release as usual
([releasing.md](../releasing.md#cutting-a-release)), which uploads as part of the release.
Read the log on the first runs:

- a signing error usually means a certificate or profile secret does not match the others;
- an upload error names an `ITMS-` code; Apple also emails the Apple ID about problems found
  after upload.

The GitHub release is not affected if this job fails; fix the cause and re-run the job.

## 8. Test the build with TestFlight

1. In App Store Connect open the app → **TestFlight**. The build appears after processing,
   usually within the hour.
2. Add yourself under **Internal Testing** and install the build with the TestFlight app on
   a Mac.
3. Check, on that build:
   - the review-notes walkthrough in [README.md](README.md), with the demo account;
   - that state from an existing Developer ID install arrives on first launch (accounts,
     profiles, favorites);
   - that Settings shows "Mac App Store" in the version line and no **Updates** row;
   - an expiry notification, and managed configuration if you have a device management
     profile to hand. Neither has been run under the App Sandbox.

The Store build and the Developer ID build share a bundle ID. Keep one of them on a given
Mac: the first launch of the Store build moves the settings and state into its container.

## 9. Fill in the listing

In the app's **Distribution** tab, on the version page (1.x Prepare for Submission):

1. **Screenshots**: upload the five pictures in [screenshots/](screenshots/) in order.
2. **Promotional Text**, **Description**, **Keywords**, **Support URL**, **Marketing URL**,
   **Copyright**: copy from [README.md](README.md).
3. **Build**: choose the build you tested.
4. **App Review Information**: your contact details, the demo account, and the review notes
   from [README.md](README.md).

In the sidebar:

5. **App Information**: subtitle, categories, and the age-rating questionnaire (answer "No"
   or "None" throughout).
6. **Pricing and Availability**: Free, and the countries you want.
7. **App Privacy**: the privacy policy URL, then **Data Not Collected**, as discussed in
   [README.md](README.md).

The export-compliance question does not appear, because the build declares
`ITSAppUsesNonExemptEncryption` as false.

## 10. Submit

1. On the version page choose manual or automatic release, then **Add for Review** and
   **Submit**.
2. Review normally takes a day or two. A rejection arrives in App Store Connect with the
   guideline it cites; reply there, or upload a new build and resubmit.
3. When it is approved, release it (if you chose manual release).

## Later releases

Each tagged release uploads a new build. For each one: create the next version in App Store
Connect (**+ Version**), choose the new build, update **What's New** from the changelog, and
submit. The listing text and screenshots carry over until you change them.
