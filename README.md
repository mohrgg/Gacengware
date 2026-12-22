# Gacengware

Aplikasi *system tray* ringan buat Windows 10 & 11 yang otomatis mengatur ulang sistem saat kamu mulai main game, lalu mengembalikannya ke semula begitu game ditutup atau *crash*.

> Masih dalam tahap beta (`v0.1.0-beta`). Jika menemukan *bug* atau punya saran, silakan langsung buka [Issues](https://github.com/mohrgg/Gacengware/issues).

---

## Unduh

| Versi | File Download | Keterangan |
| :--- | :--- | :--- |
| **Standalone (.exe)** *(Disarankan)* | [Gacengware-v0.1.0-beta-standalone-win-x64.exe](https://github.com/mohrgg/Gacengware/releases/download/v0.1.0-beta/Gacengware-v0.1.0-beta-standalone-win-x64.exe) | 1 file `.exe` (~165 MB), langsung jalan tanpa install .NET. |
| **Lightweight (.zip)** | [Gacengware-v0.1.0-beta-lightweight-win-x64.zip](https://github.com/mohrgg/Gacengware/releases/download/v0.1.0-beta/Gacengware-v0.1.0-beta-lightweight-win-x64.zip) | Ukuran kecil (~0.8 MB), butuh [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0). |

Halaman rilis lengkap bisa dilihat di [GitHub Releases](https://github.com/mohrgg/Gacengware/releases).

## Cara Pakai

1. Unduh lalu jalankan file `.exe` di atas. Kalau Windows SmartScreen muncul, pilih **More info** -> **Run anyway**.
2. Ikon aplikasi akan muncul di *system tray* (pojok kanan bawah). Klik kiri untuk membuka menu, atau tekan `Ctrl+Alt+G` untuk mengaktifkan/mematikan Game Mode secara manual.
3. Buka **Settings** untuk menyesuaikan vibrance per monitor, perangkat audio, *hotkey*, atau menambah game secara manual.

*Catatan: Fitur untuk menjeda Windows Services (seperti `WSearch`) butuh akses Admin—aktifkan lewat **Settings -> System & Audio -> Restart as Admin**. Fitur lainnya tetap berjalan normal tanpa Admin.*

## Apa Saja yang Dilakukan?

* **Deteksi Game Otomatis:** Mengenali game dari Steam, Riot Games (termasuk Valorant), Epic, XboxGames, folder `Games`, atau aplikasi *fullscreen*.
* **NVIDIA Digital Vibrance:** Mengatur vibrance otomatis untuk 1, 2, atau 3+ monitor via NVAPI. Naik saat *in-game*, kembali normal saat Alt+Tab.
* **EcoQoS / Efficiency Mode:** Membatasi penggunaan *resource* aplikasi latar belakang (browser, Discord, Spotify, dll.) tanpa menutupnya.
* **Power Plan & Timer Resolution:** Pindah ke *High/Ultimate Performance* dan timer 0.5 ms selama bermain, lalu balik ke setelan awal setelah selesai.
* **Audio Switcher:** Otomatis mengganti *default output* audio (misal dari speaker ke headset).
* **Do Not Disturb & Pause Service:** Meredam notifikasi, menjeda Wallpaper Engine, dan opsi mematikan sementara *service* non-kritis.
* **Rollback Aman (Crash-Safe):** Semua konfigurasi awal disimpan sebelum diubah, jadi setelan PC tetap pulih meski mati lampu atau *crash*.
* **Verifikasi Sistem:** Cek status masing-masing modul langsung dari antarmuka aplikasi.

## Keamanan Anti-Cheat

Gacengware tidak melakukan *DLL injection*, *memory reading/patching*, maupun *overlay hook*. Semua perubahan hanya menggunakan API resmi Windows dan NVIDIA NVAPI. Aman digunakan bersama **Vanguard, VAC, Faceit AC, EAC, dan BattlEye**.

## Build dari Source

Prasyarat: Windows 10 (1809+) / Windows 11 x64 dan [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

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
