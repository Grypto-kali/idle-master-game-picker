# 🎮 Idle Master Game Picker

**Idle Master Game Picker** fetches your Steam games and lets you pick which ones to idle for playtime.
It generates ready-to-use idle scripts for **Windows** or **Linux**, using either:

- **[Idle Master Extended](https://github.com/JonasNilson/idle_master_extended)**'s `steam-idle.exe` (Windows, needs a running Steam client), or
- **[ArchiSteamFarm (ASF)](https://github.com/JustArchiNET/ArchiSteamFarm)** (Windows and Linux, no Steam client needed)

The scripts idle up to 32 games at a time, run each group for a set time (default 1 hour), then move on to the next group and loop forever.

---
<img width="2380" height="1567" alt="image" src="https://github.com/user-attachments/assets/089aa4ec-85f6-4e28-a352-a438fa24471e" />



## 📥 Download

👉 **Latest release:** [https://github.com/Grypto-kali/idle-master-game-picker/releases](https://github.com/Grypto-kali/idle-master-game-picker/releases)

Just download the `.zip`, extract it anywhere, and run `Idle Master Game Picker.exe`.

**On Linux**, run it with Wine:

```bash
winetricks dotnetdesktop8
wine "Idle Master Game Picker.exe"
```

When the app detects Wine, it selects **Linux + ASF** as the export target automatically.

---

## ⚙️ How to Use

1. **Get your Steam Web API key:**
   → [https://steamcommunity.com/dev/apikey](https://steamcommunity.com/dev/apikey)
   (Login and copy the key shown after registering any domain name.)

2. **Find your SteamID64:**
   - Go to your Steam profile → right-click → *Copy Page URL*
   - Examples:
     - `https://steamcommunity.com/id/YourName` → vanity name
     - `https://steamcommunity.com/profiles/7656119xxxxxxxxxx` → SteamID64
   - The app automatically resolves vanity names to SteamID64.

3. **Enter your API key + Steam ID / URL → Click “Fetch games”**

4. **Select the games you want**

5. **Set the idle options** (bottom row):
   - **Games per group** – how many games idle at the same time (1–32)
   - **Run seconds** – how long each group is idled
   - **Cooldown seconds** – pause between groups

6. **Choose the export target** under **Export for**:
   - Operating system: **Windows** or **Linux**
   - Tool: **steam-idle.exe** or **ArchiSteamFarm (ASF)** (Linux always uses ASF)
   - **ASF bot:** your ASF bot name (the config file name without `.json`), or `ASF` for all bots

7. **Click Export** and choose a folder. The app shows the next steps when it's done.

---

## 📦 What It Generates

All exports include `selected_games.csv` (list of selected games, `appid,name`).

| Export for | Files | How to run |
|------------|-------|------------|
| Windows + steam-idle.exe | `games.ps1`, `start.bat` | Put the files next to `steam-idle.exe`, start Steam, run `start.bat` |
| Windows + ASF | `idle_asf.ps1`, `start.bat` | Start `ArchiSteamFarm.exe`, then run `start.bat` |
| Linux + ASF | `idle_asf.sh` | Start `./ArchiSteamFarm`, then `chmod +x idle_asf.sh && ./idle_asf.sh` |

While a script runs, press `y` to skip the current timer and `Ctrl+C` to stop idling.

---

## 🤖 Using ArchiSteamFarm (ASF)

ASF logs in to your Steam account by itself, so the Steam client does not have to be open. This makes it a good fit for Linux or for a server that runs all the time.

1. Download ASF for your system from the [ASF releases](https://github.com/JustArchiNET/ArchiSteamFarm/releases) (`ASF-win-x64.zip` or `ASF-linux-x64.zip`) and extract it.
2. Create a bot config in ASF's `config` folder, for example with the [ASF Config Generator](https://justarchinet.github.io/ASF-WebConfigGenerator/) (**Bot** tab). Set:
   - `SteamLogin` and `SteamPassword`
   - `Enabled`: `true`
   - `FarmingPreferences`: **FarmingPausedByDefault** (stops ASF from farming cards, so it idles your selected games)
   - `GamesPlayedWhileIdle`: **leave empty** (the exported script picks the games)
   - Recommended: `OnlineStatus`: **Invisible**, so your friends don't see you online and "in-game" around the clock while ASF idles (playtime is still counted)
   - Optional: `RemoteCommunication`: **None** to stop the account from joining the ASF Steam group automatically
3. Start ASF and wait until it has logged in, then run the exported script.

**Tips**

- Playing on another computer is fine: when you start a game, ASF steps aside and continues idling after you close it.
- To avoid a plain-text password in the config, see ASF's [Security](https://github.com/JustArchiNET/ArchiSteamFarm/wiki/Security) page (for example `PasswordFormat` AES with `--input-cryptkey`).
- If ASF keeps reconnecting without logging in, set `"SteamProtocols": 4` (WebSocket) in `config/ASF.json`.
- On a server, run ASF and the script inside `tmux` or `screen` so they keep running after you log out.

---

## 🧾 Requirements

- Windows 10/11, or Linux with Wine (for the picker app itself)
- .NET 8.0 Desktop Runtime or newer (on Linux: `winetricks dotnetdesktop8`)
- Steam Web API key
- One of:
  - [Idle Master Extended](https://github.com/JonasNilson/idle_master_extended) (`steam-idle.exe`, Windows only)
  - [ArchiSteamFarm](https://github.com/JustArchiNET/ArchiSteamFarm) (Windows or Linux; the Linux script also needs `bash` and `curl`)

---

## 🛠️ Building from source

```bash
dotnet publish -c Release -r win-x64
```

On Linux, add `-p:EnableWindowsTargeting=true` to build the Windows Forms app.
