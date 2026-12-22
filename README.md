<p align="center">
  <img src="src/Gacengware/Assets/gacengware-logo.png" width="72" alt="Gacengware" />
</p>

<h1 align="center">Gacengware</h1>

<p align="center">
  Gaming companion ringan untuk Windows 10 &amp; 11. Semua perubahan otomatis balik ke normal saat game ditutup atau crash.
</p>

<p align="center">
  <img src="https://img.shields.io/badge/release-v0.1.0--beta-F59E0B?style=flat-square" alt="v0.1.0-beta" />
  <img src="https://img.shields.io/badge/os-Windows%2010%20%2F%2011-0078D4?style=flat-square" alt="Windows 10 / 11" />
  <img src="https://img.shields.io/badge/dotnet-10-512BD4?style=flat-square" alt=".NET 10" />
  <img src="https://img.shields.io/badge/license-MIT-blue?style=flat-square" alt="MIT" />
</p>

> Masih tahap **beta (`v0.1.0-beta`)**. Kalau ketemu bug atau ada saran, langsung buka [Issues](../../issues).

## Download

Ambil file rilis terbaru di halaman **[Releases](../../releases)**:

- **`Gacengware-v0.1.0-beta-standalone-win-x64.exe`** (disarankan): langsung jalan tanpa perlu install .NET.
- **`Gacengware-v0.1.0-beta-lightweight-win-x64.zip`** (~0.8 MB): butuh [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).

## Cara Pakai

1. Jalankan `Gacengware.exe`. Kalau muncul SmartScreen, klik **More info -> Run anyway**.
2. Ikon akan muncul di System Tray (pojok kanan bawah). Klik kiri untuk buka menu, atau tekan `Ctrl+Alt+G` untuk toggle Game Mode.
3. Buka **Settings** untuk atur monitor vibrance, audio device, hotkey, atau daftar game manual.

Khusus fitur pause/resume Windows Services (seperti `WSearch`), aktifkan lewat **Settings -> System & Audio -> Restart as Admin**. Fitur lain tetap jalan tanpa Admin.

## Fitur

- **Auto-detect game** dari Steam, Riot Games (termasuk Valorant), Epic, XboxGames, folder `Games`, dan aplikasi fullscreen.
- **Auto Digital Vibrance (NVIDIA)** untuk 1, 2, atau 3+ monitor via NVAPI. Otomatis naik saat in-game, balik normal saat Alt+Tab.
- **EcoQoS / Efficiency Mode** untuk aplikasi background (browser, Discord, Spotify, dll) tanpa menutup aplikasinya.
- **Auto Power Plan & Timer 0.5 ms** pindah ke High/Ultimate Performance saat main, balik ke setting awal setelah selesai.
- **Auto Audio Switcher** pindah default audio output otomatis (misal Speaker ke Headset).
- **Do Not Disturb & Services** redam notifikasi, pause Wallpaper Engine, dan opsional pause service non-kritis.
- **Crash-safe rollback** semua state awal disimpan dulu sebelum diubah, jadi tetap pulih walaupun PC mati mendadak.
- **System Verification** cek status tiap modul langsung dari UI.

## Anti-Cheat

Tidak memakai DLL injection, memory reading/patching, atau overlay hook. Hanya memakai API resmi Windows dan NVIDIA NVAPI. Aman untuk Vanguard, VAC, Faceit AC, EAC, dan BattlEye.

## Build dari Source

Butuh Windows 10 (1809+) / Windows 11 x64 dan [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
git clone https://github.com/mohrgg/Gacengware.git
cd Gacengware

dotnet build Gacengware.sln -c Release
dotnet test Gacengware.sln -c Release --no-build
```

Publish portable:

```powershell
# Butuh .NET 10 Desktop Runtime -> output di publish\
.\build-portable.ps1 -Mode Lightweight

# Single-file tanpa dependensi .NET -> output di publish-standalone\
.\build-portable.ps1 -Mode Standalone
```

## Config & Log

Tersimpan di `%LocalAppData%\Gacengware\` (`settings.json`, `profiles.json`, dan `logs\gacengware.log`).

## Lisensi

[MIT](LICENSE)
