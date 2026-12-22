# Gacengware

Aplikasi *system tray* ringan buat Windows 10 & 11 yang otomatis mengatur ulang sistem saat kamu mulai main game, lalu mengembalikannya ke semula begitu game ditutup (atau otomatis pulih saat aplikasi dibuka lagi setelah *crash*/mati lampu).

> Masih dalam tahap beta (`v0.1.0-beta`). Jika menemukan *bug* atau punya saran, silakan langsung buka [Issues](https://github.com/mohrgg/Gacengware/issues).

---

## Persyaratan Sistem

| Komponen | Kebutuhan |
| :--- | :--- |
| **Sistem Operasi** | Windows 10 (versi 1809 / Build 17763+) atau Windows 11, **64-bit (`x64`)** |
| **Runtime** | **Standalone (`.exe`)**: tidak perlu install apa pun.<br>**Lightweight (`.zip`)**: butuh [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0). |
| **GPU** | Semua GPU didukung untuk fitur inti. Fitur **Digital Vibrance** khusus **GPU NVIDIA** (driver resmi dengan NVAPI). |
| **Penyimpanan** | ~165 MB (Standalone) atau ~2 MB (Lightweight). |
| **Hak Akses** | Standard User (default). Akses **Administrator** hanya opsional jika memakai fitur hentikan sementara Windows Services atau *Elevated Autostart*. |

## Unduh

| Versi | File Download | Keterangan |
| :--- | :--- | :--- |
| **Standalone (.exe)** *(Disarankan)* | [Gacengware-v0.1.0-beta-standalone-win-x64.exe](https://github.com/mohrgg/Gacengware/releases/download/v0.1.0-beta/Gacengware-v0.1.0-beta-standalone-win-x64.exe) | 1 file `.exe` (~165 MB), langsung jalan tanpa install .NET. |
| **Lightweight (.zip)** | [Gacengware-v0.1.0-beta-lightweight-win-x64.zip](https://github.com/mohrgg/Gacengware/releases/download/v0.1.0-beta/Gacengware-v0.1.0-beta-lightweight-win-x64.zip) | Ukuran kecil (~0.8 MB), ekstrak dulu lalu jalankan `Gacengware.exe` (butuh [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)). |

Halaman rilis lengkap bisa dilihat di [GitHub Releases](https://github.com/mohrgg/Gacengware/releases).

## Cara Pakai

1. Unduh lalu jalankan file `.exe` di atas (ekstrak dulu jika memilih versi `.zip`). Kalau Windows SmartScreen muncul, pilih **More info** -> **Run anyway**.
2. Ikon aplikasi akan muncul di *system tray* (pojok kanan bawah). Klik kiri untuk membuka menu, atau tekan `Ctrl+Alt+G` untuk mengaktifkan/mematikan Game Mode secara manual.
3. Buka **Settings** untuk mengatur target monitor & level vibrance, perangkat audio, *hotkey*, atau menambah game secara manual.

*Catatan: Fitur untuk menghentikan sementara Windows Services (default: `WSearch`) butuh akses Admin. Aktifkan lewat **Settings -> System & Audio -> Restart as Admin**. Fitur lainnya tetap berjalan normal tanpa Admin.*

## Apa Saja yang Dilakukan?

* **Deteksi Game Otomatis:** Mengenali game dari Steam, Riot Games (termasuk Valorant), Epic, XboxGames, Ubisoft, EA/Origin, GOG, folder `Games`, atau aplikasi *fullscreen*.
* **NVIDIA Digital Vibrance:** Mengatur level vibrance otomatis untuk 1, 2, atau 3+ monitor via NVAPI (khusus GPU NVIDIA, dengan pilihan target monitor dan opsi *override* per game). Naik saat *in-game*, kembali normal saat Alt+Tab.
* **EcoQoS / Efficiency Mode:** Menurunkan prioritas & mengaktifkan *Power Throttling* pada aplikasi latar belakang (default: Chrome, Edge, Firefox, Discord, Spotify, Wallpaper Engine) tanpa menutupnya.
* **Power Plan & Timer Resolution:** Pindah ke *Ultimate/High Performance* (jika tersedia) dan meminta resolusi timer 0.5 ms selama bermain, lalu kembali ke setelan awal setelah selesai.
* **Audio Switcher *(Opsional)*:** Otomatis mengganti *default playback device* (misal dari speaker ke headset). Aktifkan dan pilih perangkat target di **Settings -> System & Audio**.
* **Do Not Disturb & Services:** Meredam notifikasi toast, menjeda Wallpaper Engine, dan opsional menghentikan sementara *service* non-kritis (khusus Admin) lalu menyalakannya kembali setelah selesai.
* **Rollback Aman (Crash-Safe):** Semua kondisi awal disimpan ke snapshot sebelum diubah. Jika aplikasi tertutup paksa atau PC mati mendadak, setelan otomatis dipulihkan saat Gacengware dijalankan lagi.
* **Verifikasi Sistem:** Cek kesiapan 6 subsistem utama langsung dari antarmuka aplikasi.

## Keamanan Anti-Cheat

Gacengware tidak melakukan *DLL injection*, *memory reading/patching*, maupun *overlay hook*. Semua perubahan hanya menggunakan API resmi Windows/COM dan NVIDIA NVAPI. Aman digunakan bersama **Vanguard, VAC, Faceit AC, EAC, dan BattlEye**.

## Build dari Source

Prasyarat: Windows 10 (1809+) / Windows 11 `x64` dan [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
git clone https://github.com/mohrgg/Gacengware.git
cd Gacengware
dotnet build Gacengware.sln -c Release
```

Publish portable:

```powershell
.\scripts\build-portable.ps1 -Mode Lightweight
.\scripts\build-portable.ps1 -Mode Standalone
```

## Lisensi

[MIT](LICENSE)
