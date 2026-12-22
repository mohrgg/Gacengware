<p align="center">
  <img src="src/Gacengware/Assets/gacengware-logo.png" width="84" alt="Gacengware Logo" />
</p>

<h1 align="center">Gacengware</h1>

<p align="center">
  <strong>Universal Gaming Companion ringan untuk Windows 10 &amp; Windows 11</strong><br />
  Optimasi performa sementara (<em>reversible</em> &amp; <em>crash-safe</em>), auto-vibrance NVIDIA multi-monitor, dan kontrol satu klik dari System Tray.
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Version-v0.1.0--beta-F59E0B?style=flat-square" alt="v0.1.0-beta" />
  <img src="https://img.shields.io/badge/OS-Windows%2010%20%26%2011-0078D4?style=flat-square&logo=windows" alt="Windows 10 & 11" />
  <img src="https://img.shields.io/badge/.NET-10%20LTS-512BD4?style=flat-square&logo=dotnet" alt=".NET 10 LTS" />
  <img src="https://img.shields.io/badge/Tests-95%2F95%20Passing-2EA043?style=flat-square" alt="Tests Passing" />
  <img src="https://img.shields.io/badge/License-MIT-blue?style=flat-square" alt="MIT License" />
</p>

---

## Tentang Gacengware

Di Windows 10 maupun Windows 11, *micro-stutter* dan penurunan *1% Low FPS* saat bermain game sering disebabkan oleh **background noise** (notifikasi, browser/aplikasi background, power plan *Balanced*, hingga audio output yang masih perlu dipindah manual) — bukan semata-mata karena kekurangan RAM.

**Gacengware** hadir sebagai aplikasi *tray-first* ringan yang otomatis mengaktifkan profil optimasi saat game berjalan, dan **otomatis mengembalikan seluruh pengaturan PC ke kondisi awal** begitu game ditutup, *Alt+Tab*, maupun setelah crash / mati lampu.

> [!NOTE]
> **Status Rilis: `v0.1.0-beta`** — Ini adalah rilis publik pertama tahap **Beta**. Seluruh fitur inti sudah teruji lewat **95 automated tests** & uji langsung di PC Windows; silakan laporkan bug, kendala kompatibilitas, atau saran fitur melalui tab **Issues**.

---

## Fitur Utama (v0.1.0-beta)

- **Smart Universal Game Auto-Detection** — Otomatis mendeteksi game dari *Steam*, *Riot Games* (termasuk *Valorant*), *Epic Games*, *XboxGames*, folder `Games`, maupun game *fullscreen* tanpa wajib daftar `.exe` manual. Launcher, browser, IDE, dan aplikasi komunikasi tetap dikecualikan.
- **Focus-Aware Digital Vibrance (NVIDIA NVAPI Multi-Monitor)** — Mendukung **1, 2, 3+ monitor** secara dinamis memakai pasangan API resmi (`NvAPI_GetDVCInfoEx` / `NvAPI_SetDVCLevelEx` skala `0–100%`). Warna naik saat in-game dan otomatis normal saat *Alt+Tab*.
- **EcoQoS & Priority Throttler** — Menandai aplikasi background (Chrome, Edge, Firefox, Discord, Spotify, dll.) ke **Efficiency Mode / Power Throttling** tanpa menutup aplikasinya. Dilindungi *hard denylist* & *PID reuse guard*.
- **Auto Power Plan & Timer Resolution (0.5 ms)** — Beralih otomatis ke *Ultimate / High Performance* saat bermain dan meminta presisi timer `0.5 ms` (`NtSetTimerResolution`), lalu mengembalikan skema awal secara *idempotent*.
- **Auto Audio Output Switcher** — Memindahkan *default playback device* (mis. Speaker ↔ Headset) otomatis saat masuk/keluar game melalui Core Audio COM.
- **Do Not Disturb & Background Services** — Meredam notifikasi toast (*user-mode*), *pause/resume* Wallpaper Engine, serta opsional *pause/resume* Windows Services non-kritis (seperti `WSearch`) saat dijalankan sebagai Administrator.
- **Global Hotkey (`Ctrl+Alt+G`) & Module Lock UX** — Nyalakan/matikan Game Mode dari mana saja; 5 tile modul otomatis terkunci selama sesi aktif agar pengaturan selalu sinkron dengan kondisi aktual PC.
- **Live System Verification** — Pengecekan 6 subsistem secara non-destruktif (*NVAPI, Focus Hook, EcoQoS, Power/Timer, Core Audio, DND/Services/Hotkey*) dengan animasi progres ringan inline.
- **Active Game Banner + Ikon Asli** — Menampilkan nama ramah game dan ikon asli `.exe` langsung di Quick Flyout serta tooltip System Tray.
- **Crash-Safe Atomic Rollback** — Seluruh baseline disimpan atomik ke `active_session_snapshot.json` sebelum perubahan diterapkan. Jika aplikasi dimatikan paksa atau PC mati mendadak, semua pengaturan otomatis pulih saat dijalankan lagi.
- **UI Native Windows 10 & Windows 11** — Mengikuti *accent color* Windows pengguna, `PerMonitorV2` DPI scaling, sudut membulat + Acrylic di Windows 11, sudut siku rapi ala *Action Center* di Windows 10, dan dual-font ikon (`Segoe Fluent Icons` / `Segoe MDL2 Assets`).

---

## Cara Download & Menjalankan (Untuk Pengguna Umum)

1. Buka halaman **[Releases](../../releases)** di repositori ini.
2. Pilih salah satu file sesuai kebutuhan:
   - **`Gacengware-v0.1.0-beta-standalone-win-x64.exe`** *(Direkomendasikan)* — 1 file portable langsung jalan di **Windows 10 (1809–22H2)** maupun **Windows 11**, **tanpa perlu install .NET**.
   - **`Gacengware-v0.1.0-beta-lightweight-win-x64.zip`** *(~0.8 MB)* — Ukuran super kecil, cocok untuk PC yang sudah memiliki *.NET 10 Desktop Runtime*.
3. Jalankan `Gacengware.exe`.
   - Jika muncul peringatan **Windows SmartScreen**, klik **More info → Run anyway**. *(Wajar untuk binary open-source yang belum memakai sertifikat code signing berbayar).*
4. Ikon **Gacengware** akan muncul di **System Tray** (pojok kanan bawah taskbar):
   - **Klik kiri** ikon tray untuk membuka **Quick Flyout**.
   - Tekan **`Ctrl+Alt+G`** kapan saja untuk toggle Game Mode secara manual.
   - Klik ikon **Verify** di Flyout untuk memastikan seluruh subsistem siap bekerja.
   - Buka **Settings** untuk mengatur target monitor Digital Vibrance, perangkat audio default, hotkey, daftar game, maupun autostart *Admin* opsional.

> **Catatan:** Untuk fitur *pause/resume* Windows Services (seperti `WSearch`), klik **Restart as Admin** di halaman **Settings → System & Audio**. Tanpa akses Admin, seluruh fitur lainnya tetap berjalan normal.

---

## Keamanan Anti-Cheat

Gacengware **tidak pernah** melakukan:
- *DLL injection*
- *Memory reading / patching* proses game
- *In-game overlay hooking*

Seluruh optimasi hanya memakai API resmi Windows/COM dan driver NVIDIA NVAPI, serta hanya membaca nama/path proses aktif dengan hak minimal (`PROCESS_QUERY_LIMITED_INFORMATION`). Aman digunakan bersama sistem anti-cheat seperti **Vanguard, VAC, Faceit AC, EAC, dan BattlEye**.

---

## Build dari Source (Untuk Developer)

### Prasyarat
- Windows 10 (1809+) atau Windows 11 (x64)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

### Langkah-langkah
1. Clone repositori:
   ```powershell
   git clone https://github.com/mohrgg/Gacengware.git
   cd Gacengware
   ```
2. Build solution (Release):
   ```powershell
   dotnet build Gacengware.sln -c Release
   ```
3. Jalankan seluruh automated tests:
   ```powershell
   dotnet test Gacengware.sln -c Release --no-build
   ```
4. Publish versi siap pakai:
   ```powershell
   # Versi ringan (~1.4 MB, butuh .NET 10 Desktop Runtime)
   .\build-portable.ps1 -Mode Lightweight   # -> publish\

   # Versi Standalone Single-File (tanpa dependensi .NET)
   .\build-portable.ps1 -Mode Standalone    # -> publish-standalone\
   ```

---

## Arsitektur Singkat

```text
Gacengware/
├── Gacengware.sln
├── build-portable.ps1          # Script publish Lightweight & Standalone
├── TESTING.md                  # Panduan & log pengujian per milestone
├── src/Gacengware/
│   ├── Core/                   # Engine state machine, Config, Snapshot, Hotkey, SmartDetector, Diagnostics, OS helper
│   ├── Interop/                # Win32, DWM (Win10/11), NVAPI (DVCEx), Core Audio COM
│   ├── Modules/                # NvApiVibrance, EcoQosThrottler, PowerAndTimer, AudioSwitcher, SystemServices
│   ├── Styles/                 # FluentTheme.xaml & dynamic Windows accent helper
│   ├── Tray/                   # NotifyIcon, status icon generator, icon extractor
│   ├── Assets/                 # Logo PNG & multi-size ICO
│   └── Views/                  # FlyoutWindow (on-demand) & SettingsWindow (NavigationView)
└── tests/Gacengware.Tests/     # 95 unit & regression tests (xUnit)
```

### Lokasi Data & Log Pengguna
Semua konfigurasi disimpan lokal di `%LocalAppData%\Gacengware\`:
- `settings.json` — auto-detect, smart detect, cooldown, dan global hotkey
- `profiles.json` — `GlobalDefault`, `watchedExecutables`, `ignoredExecutables`, dan `overrides`
- `active_session_snapshot.json` — hanya ada saat sesi Game Mode aktif (otomatis terhapus setelah rollback)
- `logs\gacengware.log` — log diagnostik & latensi (rotasi otomatis > 2 MB)

---

## Pengujian
Saat ini tersedia **95 automated tests** (xUnit) yang mencakup state machine, atomic snapshot & crash recovery, konversi & target multi-monitor NVAPI, EcoQoS denylist & PID reuse guard, Power/Timer idempotent release, Audio Switcher, DND/Services, Global Hotkey parser, Smart Game Detector, System Diagnostics, dan deteksi versi Windows 10/11. Detail lengkap ada di [TESTING.md](TESTING.md).

---

## Roadmap & Next Steps
- **Multi-GPU Color Control:** Dukungan **AMD (`ADLX`)** dan **Intel (`IGCL`)** selain NVIDIA NVAPI.
- **Post-Game Performance Digest:** Ringkasan FPS / 1% Low / suhu tanpa overlay berat (via ETW / PresentMon).
- **Network Bandwidth Watchdog:** Deteksi proses background penyedot bandwidth saat bermain game online.

## Kontribusi & Lisensi
Issue, saran fitur, dan Pull Request sangat diterima! Proyek ini dirilis di bawah lisensi [MIT](LICENSE).
