# Gacengware (`v0.1.0-beta`) — Testing Guide & Log

Dokumen ini menjadi standar pengujian per tahap pengembangan menuju rilis publik pertama **`v0.1.0-beta`**. **Setiap tahap wajib memiliki pengujian otomatis (`dotnet test`) dan checklist uji interaktif.**

---

## Cara Menjalankan Automated Tests

```powershell
dotnet test E:\Gacengware\Gacengware.sln --configuration Release --verbosity normal
```

---

## Ringkasan Pengujian Sebelumnya
- **Milestone 1–4 (v1.5) *(Lulus)*:** 66 automated tests, live hardware verification (`NVAPI DVCEx`, `EcoQoS`, `Power/Timer`, `Core Audio`, `DND/Services`, `Global Hotkey Ctrl+Alt+G`), dan crash-recovery drill.

---

## v1.6 — Polish, Logo, Active Game Icon, Live Verification & Fluent 2 UI

### A. Automated Tests (70 Tests Total)
- **`GameModeEngineTests` (+2 tests):**
  - `ToggleQuickTile_BlocksOptimizationModulesWhileSessionActive`
  - `ActiveGameInfo_TracksExecutablePathDisplayNameAndLastModuleResults`
- **`SystemDiagnosticsServiceTests` (2 tests):**
  - `RunFullCheckAsync_AllHealthy_ReturnsSixPassedChecks`
  - `RunFullCheckAsync_NvApiDownAndAudioUnplugged_ReportsFailedAndWarning`

### B. Checklist Uji Interaktif (Desktop Windows 11)
1. **Logo & Ikon Aplikasi:** Cek ikon **`Gacengware.exe`** di `E:\Gacengware\publish\`, ikon logo + *status badge dot* di System Tray, serta logo di header Flyout & Settings.
2. **Tampilan Fluent 2 Native:** Buka **Quick Flyout** & **Settings** → pastikan bersih ala Windows 11 / PowerToys (tanpa neon hijau gaming, tanpa kontrol abu-abu default WPF, warna aksen mengikuti Windows 11).
3. **Active Game + Icon:** Buka **Notepad** (atau game yang sudah ditambahkan) → buka Flyout → pastikan ikon asli `.exe` dan nama ramah muncul di Hero Strip & tooltip Tray.
4. **Locked Tiles Saat ON:** Nyalakan Game Mode (`Ctrl+Alt+G`) → pastikan 5 tile modul menampilkan pill **`Turn off to edit`** dan tidak bisa diklik (sementara `Auto-Detect` tetap bisa diubah). Matikan Game Mode → kunci langsung terbuka.
5. **Live Verification:** Klik ikon **Verify** (grafik/audit) di Hero Strip Flyout atau halaman **Verification** di Settings → pastikan animasi progress bar berjalan halus ~1 detik dan menampilkan hasil `6/6` tanpa menutup Flyout.

---

## v1.6.1 — Smart Universal Game Auto-Detection

### A. Automated Tests (+14 tests — 84 Tests Total)
- **`SmartGameDetectorTests`:**
  - `ValorantInRiotGames_AutoDetectsWithoutManualList` (windowed & fullscreen)
  - `LaunchersAndBrowsers_AreNeverFalselyDetectedEvenFullscreen` (9 Theory cases: Riot Client, Steam, Chrome, Edge, VS Code, Discord, VLC, Explorer)
  - `CustomFolderFullscreenGame_AutoDetectsWhenFullscreen`
  - `IgnoredExecutables_OverridesSmartDetection`
  - `SmartAutoDetectDisabled_RequiresExplicitWatchedList`

### B. Uji Interaktif
1. Klik langsung jendela **Valorant** (tanpa menambahkannya ke daftar manual) → **Gacengware** otomatis aktif (**hijau**), ikon Valorant muncul di Hero Strip Flyout, Vibrance/EcoQoS/Power/Audio/DND aktif otomatis.
2. *Alt+Tab* ke browser/VS Code → status berubah **kuning** (`In background`), warna monitor kembali normal.
3. Klik **Settings → Games & Hotkey** → toggle **Smart Universal Game Detection** tersedia bila ingin mematikan mode otomatis cerdas dan memakai daftar manual saja.

---

## v1.6.2 — Kompatibilitas Windows 10 (1809+) & Windows 11

### A. Automated Tests (+11 tests — 95 Tests Total)
- **`OsVersionHelperTests`:**
  - `IsWindows11Build_DistinguishesWin10AndWin11Correctly` (`17763`, `19045` → Win10; `22000`, `26100` → Win11)
  - `NeedsLegacyDarkModeAttribute_TrueOnlyForWin10Pre20H1` (`17763`, `18363` → attribute `19`; `19041+` → attribute `20`)
  - `HasSystemWideTimerByDefault_TrueOnWin10FalseOnWin11`
  - `DescribeOs_FormatsWin10AndWin11LabelsCleanly`

### B. Checklist Distribusi Windows 10 / 11
1. Untuk PC yang **sudah** punya `.NET 10 Desktop Runtime`: jalankan `E:\Gacengware\publish\Gacengware.exe`.
2. Untuk PC Windows 10 / 11 **tanpa `.NET 10`**: salin **`E:\Gacengware\publish-standalone\Gacengware.exe`** (single-file self-contained, langsung jalan).
3. Di Windows 10: pastikan sudut `FlyoutWindow` siku `90°`, seluruh ikon `Segoe MDL2 Assets` tampil rapi, dan diagnostik Power/Timer menampilkan `System-wide (Win10)`.
