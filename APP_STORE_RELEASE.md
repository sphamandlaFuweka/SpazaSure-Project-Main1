# Releasing SpazaSure to the App Store (from Windows, no Mac)

GitHub's Mac machines build, sign and upload the iOS app. You create the signing files on
Apple's website and add them to GitHub as secrets. The app is **iPhone-only** and its
bundle ID is **`com.spazasure.spazasureapp`**.

Run the commands below in **Git Bash**, which includes OpenSSL. Keep everything you
create in a private folder, e.g. `C:\Users\<you>\spazasure-keys\ios`, and back it up off
this computer.

## 1. Register the app with Apple (once)

1. Go to [developer.apple.com/account](https://developer.apple.com/account), then
   **Certificates, IDs & Profiles**, then **Identifiers**, and click **+**.
   - Choose **App IDs**, then **App**.
   - Description: `SpazaSure`. Bundle ID: **Explicit**, `com.spazasure.spazasureapp`.
   - Under Capabilities, tick **Push Notifications**. Register.
2. Go to [appstoreconnect.apple.com](https://appstoreconnect.apple.com), then **Apps**, then
   **+**, then **New App**.
   - Platform: iOS. Name: `SpazaSure`. Language: English (U.K.).
   - Bundle ID: `com.spazasure.spazasureapp`. SKU: `spazasure-ios`.

## 2. Distribution certificate (once a year)

```bash
cd ~/spazasure-keys && mkdir -p ios && cd ios
openssl genrsa -out dist.key 2048
# MSYS_NO_PATHCONV stops Git Bash turning "/CN=..." into a Windows path
MSYS_NO_PATHCONV=1 openssl req -new -key dist.key -out dist.csr -subj "/CN=GEOTX (PTY) LTD/C=ZA"
```

In **Certificates**, click **+**, then **Apple Distribution**. Upload `dist.csr` and
download `distribution.cer` into the same folder. Then run:

```bash
openssl x509 -inform DER -in distribution.cer -out dist.pem
# Pick a strong password: it becomes IOS_DIST_CERT_PASSWORD
openssl pkcs12 -export -legacy -inkey dist.key -in dist.pem -out dist.p12
base64 -w0 dist.p12 > dist.p12.base64.txt
```

## 3. App Store provisioning profile (renew when the certificate changes)

1. In **Profiles**, click **+**, then **App Store Connect** (under Distribution).
2. Choose the `com.spazasure.spazasureapp` App ID and the certificate from step 2.
3. Name it `SpazaSure App Store` and download it as `SpazaSure_App_Store.mobileprovision`.
4. Encode it:

```bash
base64 -w0 SpazaSure_App_Store.mobileprovision > profile.base64.txt
```

## 4. App Store Connect API key (once)

1. In App Store Connect, go to **Users and Access**, then **Integrations**, then
   **App Store Connect API**, then **Team Keys**, and click **+**.
2. Name it `GitHub upload` and give it the **App Manager** role.
3. Note the **Issuer ID** and the **Key ID**.
4. Download the `.p8` file. Apple only lets you download it once.

## 5. GitHub secrets

Go to the repository's **Settings**, then **Secrets and variables**, then **Actions**, then
**New repository secret**:

| Secret | Value |
| --- | --- |
| `IOS_DIST_CERT_P12_BASE64` | contents of `dist.p12.base64.txt` |
| `IOS_DIST_CERT_PASSWORD` | the password from step 2 |
| `IOS_PROVISIONING_PROFILE_BASE64` | contents of `profile.base64.txt` |
| `APP_STORE_CONNECT_KEY_ID` | the Key ID |
| `APP_STORE_CONNECT_ISSUER_ID` | the Issuer ID |
| `APP_STORE_CONNECT_PRIVATE_KEY` | the whole `.p8` file, including the BEGIN/END lines |

## 6. Build and upload

1. Go to **Actions**, then **Build Mobile Apps (Android + iOS)**, then **Run workflow**.
2. Tick **app_store_release**. Tick **play_store_release** too if you are releasing
   Android at the same time.
3. When the run is green, the build appears in App Store Connect under **TestFlight**
   within about 10 to 30 minutes.

Each upload needs a higher build number, the part after `+` in
`spazasure_app/pubspec.yaml` (e.g. `1.0.0+28` → `1.0.0+29`).

## 7. Submit for review (in App Store Connect)

- **App Information**:
  - Category: Shopping (secondary: Business).
  - Privacy Policy URL: `https://portal.spazasure.co.za/privacy`.
- **App Privacy**: declare what the app collects and why:
  - name, phone and email;
  - precise location (delivery);
  - photos (documents, product scans);
  - ID document and selfie (identity check, via Didit);
  - purchases;
  - device ID (push notifications).
- **Version 1.0.0**: description, keywords, support URL, and screenshots for the
  **6.9" iPhone** (1320×2868). Apple scales them for smaller iPhones.
- **App Review Information**: sign-in details for a test shopper and a test shop owner.
  Add a note that identity checks use Didit and that payments use Paystack (card) for
  physical goods, so Apple's in-app purchase doesn't apply.
- Choose the TestFlight build and click **Submit for Review**. A first review usually
  takes 1 to 3 days.
