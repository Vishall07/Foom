# Foom — Loom-Like Screen Recorder for Windows (WPF • .NET 10 • x64)

**Foom** is a Loom-inspired screen and webcam recorder for **Windows 10 (version 2004+) and Windows 11 (`x64`)**, built with **C#, WPF, .NET 10, and MVVM**.

It records your screen, movable/resizable webcam overlay, microphone, and system audio locally into a **crash-safe Fragmented MP4 (H.264)** file first, then uploads to a **`My Recordings`** folder in your **Google Drive** using a chunked **resumable upload** and gives you an instant **"Copy link"** share URL.

---

## Features

### Screen & Webcam Recording
- **Hardware-accelerated H.264 Fragmented MP4 (`fMP4`)**: Powered by `ScreenRecorderLib` (`v7.0.1`). Video data is written continuously in independent fragments so an unexpected crash or power loss does not ruin the entire recording.
- **Customizable Webcam Overlay**: Defaults to **Bottom-Left** of the video; move it to **Bottom-Right**, resize it (**Small / Medium / Large** or `140–480 px` slider), or turn it **Off**—both before recording and **live during recording**.
- **Device Pickers**: Choose which **Monitor**, **Camera**, **Microphone**, and **System Audio** output to capture.
- **Countdown, Pause, Resume & Stop**: Configurable `3s` / `5s` / `0s` countdown overlay (`Esc` to cancel).
- **Capture-Excluded Floating Control Bar**: Compact draggable pill bar that stays visible on your physical monitor while remaining **completely invisible in the recorded video** (`WDA_EXCLUDEFROMCAPTURE`).
- **Global Hotkeys**:
  - `Ctrl + Shift + R` — Start / Stop recording
  - `Ctrl + Shift + P` — Pause / Resume recording
  - `Ctrl + Shift + M` — Move webcam (`Bottom-Left` ↔ `Bottom-Right`)
  - `Ctrl + Shift + V` — Toggle webcam overlay On / Off

### Google Drive Cloud Sharing
- **Privacy-First OAuth (`drive.file` only)**: Uses `Google.Apis.Drive.v3` with the system browser. Requests **only** the `https://www.googleapis.com/auth/drive.file` scope (Foom can only see files and folders that Foom itself creates—never your personal Drive documents).
- **Windows DPAPI Token Encryption**: OAuth refresh and access tokens are encrypted at rest with **Windows DPAPI** (`ProtectedData` / `DataProtectionScope.CurrentUser`) under `%LOCALAPPDATA%\Foom\DriveAuthTokens\`.
- **Resumable Upload + Progress Bar + Retry**: Uploads to a **`My Recordings`** folder in 512 KB resumable chunks. Your local MP4 file is **always kept on disk** until the upload and sharing step succeed, so you can safely **Retry** if your connection drops.
- **Instant Share Link**: Automatically sets permission `type: "anyone"`, `role: "reader"`, `allowFileDiscovery: false` and displays a **Copy link** button.
- **Past Recordings Manager**: Lists past recordings from **`My Recordings`** with **Copy link**, **Rename**, **Turn off sharing** (reverts to Private), and **Delete**.

---

## 1. Prerequisites

Before building Foom on Windows 10 (version 2004 / build 19041 or newer) or Windows 11 (`x64`), install:

1. **[.NET 10 SDK (x64)](https://dotnet.microsoft.com/download/dotnet/10.0)**
   Verify in PowerShell or Command Prompt:
   ```powershell
   dotnet --version
   ```
2. **[Microsoft Visual C++ Redistributable (2015–2022, x64)](https://aka.ms/vs/17/release/vc_redist.x64.exe)**
   *(Already installed on most Windows PCs; required by `ScreenRecorderLib`'s native Media Foundation engine.)*

---

## 2. Google Cloud Setup (Beginner-Friendly Step-by-Step)

To let Foom upload recordings to your Google Drive, you need a free **Desktop OAuth 2.0 Client ID** from Google Cloud. This takes about 3–5 minutes and costs **$0**.

### Step 1: Create a Google Cloud Project
1. Open the [Google Cloud Console](https://console.cloud.google.com/) and sign in with your Google account.
2. Click the **Project dropdown** at the top-left of the page (next to the Google Cloud logo) and click **New Project**.
3. Enter a project name (for example, `Foom Recorder`) and click **Create**.
4. Make sure `Foom Recorder` is selected in the top-left Project dropdown.

### Step 2: Enable the Google Drive API
1. In the left sidebar, go to **APIs & Services → Library** (or search `"Google Drive API"` in the top search bar).
2. Click **Google Drive API**.
3. Click the blue **Enable** button and wait a few seconds until it says *API Enabled*.

### Step 3: Configure the OAuth Consent Screen
1. In the left sidebar, go to **APIs & Services → OAuth consent screen** (in newer Google Auth Platform layouts, click **Get started** under *Google Auth Platform / Branding*).
2. Choose **External** (unless you have a corporate Google Workspace organization and want Internal) and click **Create** / **Next**:
   - **App name**: `Foom`
   - **User support email**: Select your email address.
   - **Developer contact information**: Enter your email address.
   - Click **Save and Continue**.
3. **Scopes** (Data Access):
   - Click **Add or Remove Scopes**.
   - Find and check **`.../auth/drive.file`** (*"See, edit, create, and delete only the specific Google Drive files you use with this app"*).
   - Click **Update**, then **Save and Continue**.
4. **Test Users** *(Important while your app is in Testing mode!)*:
   - Under **Audience → Test users**, click **+ Add Users**.
   - Type **your own Gmail address** (and any friends/teammates who will sign in with this config), click **Add**, then **Save and Continue**.

### Step 4: Create Desktop OAuth Client Credentials
1. In the left sidebar, go to **APIs & Services → Credentials** (or **Google Auth Platform → Clients**).
2. Click **+ Create Credentials** at the top and choose **OAuth client ID**.
3. For **Application type**, select **Desktop app** *(do **not** pick Web application)*.
4. Name it `Foom Windows Desktop` and click **Create**.
5. In the popup dialog, click **Download JSON** to save the `.json` file to your computer.

### Step 5: Enter Your Credentials Directly in Foom (Excluded from Git)
You do **not** need to edit any config files manually before starting Foom—the app launches immediately with zero setup:

- **Option A — Paste Directly Inside the App (Easiest)**:
  1. Launch **Foom** and click **⚙ Setup in App** (or click **Sign in with Google**).
  2. Paste your **Desktop OAuth Client ID** and **Client Secret** directly into the two fields (or click **Or Import JSON File...** to pick your downloaded `.json` file).
  3. Click **Save & Sign In** — Foom automatically saves the credentials to `google_oauth.json` (or `%APPDATA%\Foom\google_oauth.json` when installed), which is excluded from Git via `.gitignore`.

- **Option B — Manual File Copy**:
  1. Rename your downloaded file to **`google_oauth.json`** and place it in the repository root (`Foom\google_oauth.json`, next to `google_oauth.example.json`).

### Step 6: Sign In for the First Time
1. Click **Sign in with Google** in Foom.
2. Your default web browser opens automatically. Pick the Google account you added under **Test Users**.
3. Because your Google Cloud project is in personal *Testing* mode, Google will show *"Google hasn't verified this app"* — click **Continue**, check the permission box if prompted, and click **Continue**.
4. Close the browser tab once it says *"Received verification code. You may now close this window."* Foom encrypts your token with Windows DPAPI so you stay signed in automatically on future launches!

---

## 3. Building and Running from Source

Open **PowerShell** or **Command Prompt** in the repository root (`Foom\`):

### Restore & Build (Debug x64)
```powershell
dotnet restore Foom.sln
dotnet build Foom.sln -c Debug -p:Platform=x64
```

### Run the App
```powershell
dotnet run --project src\Foom\Foom.csproj -p:Platform=x64
```

### Publish a Standalone Release Folder (`win-x64`, No .NET Install Required on Target PCs)
```powershell
dotnet publish src\Foom\Foom.csproj -c Release -r win-x64 --self-contained true -p:Platform=x64 -o publish\win-x64
```
This creates a complete standalone `x64` desktop build inside `publish\win-x64\Foom.exe` that includes the .NET 10 runtime and `ScreenRecorderLib`.

---

## 4. Creating a Windows Installer (`FoomSetup.exe`)

This repository includes a ready-to-use **Inno Setup 6** installer script at [`installer/FoomSetup.iss`](installer/FoomSetup.iss). It packages your published `win-x64` release into a single Windows 10/11 (`x64`) installer executable (`FoomSetup-1.0.0-win-x64.exe`) and automatically excludes any local `google_oauth.json` or `client_secret*.json` files so you never bundle personal secrets into an installer!

### Step 1: Publish the Release Build
From the repository root, run:
```powershell
dotnet publish src\Foom\Foom.csproj -c Release -r win-x64 --self-contained true -p:Platform=x64 -o publish\win-x64
```

### Step 2: Install Inno Setup 6 (Free)
Install via **winget** in PowerShell:
```powershell
winget install --id JRSoftware.InnoSetup -e
```
*(Or download Inno Setup 6 directly from [jrsoftware.org/isdl.php](https://jrsoftware.org/isdl.php).)*

### Step 3: Build the Installer
- **Using the Inno Setup GUI**:
  1. Double-click `installer\FoomSetup.iss` to open it in **Inno Setup Compiler**.
  2. Click **Build → Compile** (or press `Ctrl + F9`).

- **Or from PowerShell (CLI)**:
  ```powershell
  & "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" installer\FoomSetup.iss
  ```

### Step 4: Find Your Installer
Your finished installer will be created at:
```text
installer_output\FoomSetup-1.0.0-win-x64.exe
```
*(Note: `publish/` and `installer_output/` are excluded in `.gitignore`.)*
When a user installs `FoomSetup-1.0.0-win-x64.exe`, they can launch **Foom** from the Start Menu and click **Import OAuth JSON...** to store their OAuth credentials safely in `%APPDATA%\Foom\google_oauth.json`.

---

## 5. Project Structure

```text
Foom/
├── Foom.sln
├── .gitignore                        # Excludes bin/, obj/, publish/, google_oauth.json, client_secret*.json
├── google_oauth.example.json         # Safe template showing expected Desktop OAuth JSON format
├── installer/
│   └── FoomSetup.iss                 # Inno Setup 6 Windows 10/11 x64 installer script
└── src/
    └── Foom/
        ├── Foom.csproj               # .NET 10 WPF x64 project
        ├── app.manifest              # Windows 10/11 compatibility & PerMonitorV2 DPI awareness
        ├── App.xaml / App.xaml.cs    # Dark theme styles & service composition root
        ├── MainWindow.xaml(.cs)      # Main recorder studio + Google Drive & Local library
        ├── Models/                   # Device, local recording, Drive recording & config models
        ├── Mvvm/                     # ObservableObject, RelayCommand, AsyncRelayCommand, Converters
        ├── Services/
        │   ├── ScreenRecordingService.cs   # ScreenRecorderLib H.264 fMP4, overlays & audio
        │   ├── DeviceDiscoveryService.cs   # Monitor, camera, mic & loopback discovery
        │   ├── GlobalHotkeyService.cs      # Win32 RegisterHotKey global shortcuts
        │   ├── NativeMethods.cs            # WDA_EXCLUDEFROMCAPTURE & display DPI helpers
        │   ├── LocalRecordingsService.cs   # Local staging folder (%USERPROFILE%\Videos\Foom)
        │   ├── OAuthConfigService.cs       # Git-excluded google_oauth.json loader & importer
        │   ├── DpapiTokenDataStore.cs      # Windows DPAPI encrypted OAuth IDataStore
        │   └── GoogleDriveService.cs       # Drive v3 OAuth, resumable upload, sharing & CRUD
        ├── ViewModels/
        │   └── MainViewModel.cs            # Full MVVM state & command orchestration
        └── Views/
            ├── CountdownWindow.xaml(.cs)           # Monitor-centered countdown (excluded from capture)
            └── FloatingControlBarWindow.xaml(.cs)  # Draggable floating pill bar (excluded from capture)
```
