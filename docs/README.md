# iFluent (iPhone Fluent Controller)

Aplikasi desktop Windows untuk mengendalikan iPhone dari PC: menampilkan layar iPhone di jendela aplikasi (mirroring) lewat Wi-Fi atau Tailscale, mengirim sentuhan dan ketikan keyboard ke iPhone, menyinkronkan clipboard dua arah, dan tetap berjalan di tray saat jendela ditutup.

Aplikasi ini dibuat dengan WinUI 3 di atas .NET 8 (Windows App SDK). Kode sumber ada di folder `src/`.

## Cara Membaca Dokumentasi Ini

Dokumen ditulis untuk orang yang belum pernah melihat kode ini. Setiap alur dijelaskan dalam dua bagian:

- **Yang terjadi**: apa yang dilihat pengguna atau dilakukan aplikasi, dengan bahasa biasa.
- **Di kode**: file dan fungsi yang melakukannya, ditulis lengkap dengan folder (`src/...`), supaya bisa langsung dibuka.

Nama yang muncul di teks, misalnya `MainWindow` atau `AppController`, adalah nama class di kode. Kalau sebuah nama hanya berarti sesuatu di dalam kode, dokumen akan menyebutnya sebagai bagian dari "Di kode".

## Daftar Dokumen

| Dokumen | Isi |
|---|---|
| [architecture.md](architecture.md) | Struktur folder, class utama, apa yang terjadi saat aplikasi dibuka dan ditutup, aturan thread, lokasi data |
| [pairing.md](pairing.md) | Apa yang terjadi sejak iPhone dicolok USB sampai mirroring mulai lewat Wi-Fi, termasuk semua dialog |
| [mirror.md](mirror.md) | Cara aplikasi mencari iPhone di jaringan, menyambung, menyalakan layanan (layar, suara, sentuhan, clipboard), dan memutus sesi |
| [clipboard.md](clipboard.md) | Cara clipboard PC dan iPhone saling menyalin tanpa saling memantulkan isi yang sama |
| [tray.md](tray.md) | Perilaku tombol X, minimize, tray icon, menu tray, dan keluar aplikasi |

## Tiga Lapisan Kode

1. **Protokol Apple** (`src/lib/`). Kode yang berbicara langsung dengan iPhone lewat USB dan jaringan: usbmux (daftar device USB), Lockdown (pairing dan service), RemotePairing (koneksi nirkabel), tunnel CoreDevice, HID (sentuhan dan keyboard), display stream, dan pasteboard (clipboard). Lapisan ini tidak tahu apa-apa soal UI.
2. **Logika aplikasi** (`src/Services/` dan `src/Pages/`). Menyimpan state, mengatur urutan langkah, dan memanggil protokol. Contoh: `OnboardingController` mengatur alur colok USB, `MirroringController` mengatur sesi mirroring, `ClipboardServer` mengatur clipboard.
3. **Tampilan** (`MainWindow.xaml` dan `src/Shell/`). Jendela WinUI, navigasi halaman, dialog, dan tray icon.

## Data Aplikasi

Semua file yang dibuat aplikasi ada di folder `iFluentData` yang berada di sebelah file `iFluent.exe`. Aplikasi tidak menulis ke folder pengguna Windows (`%LOCALAPPDATA%`, `%TEMP%`, Documents). Daftar file lengkap ada di [architecture.md](architecture.md) bagian 7.

## Build

```
dotnet build iFluent.csproj -c Release
```

Hasilnya `bin\Release\net8.0-windows10.0.26100.0\win-x64\iFluent.exe`. Jalankan file itu untuk membuka aplikasi.

Perhatian: menambahkan `-p:Platform=x64` membuat hasil build masuk ke `bin\x64\Release\...`, bukan ke folder di atas. Kalau setelah build aplikasi terlihat tidak berubah, cek folder mana yang baru saja ditulis.

Untuk membuat satu file exe portabel:

```
dotnet publish iFluent.csproj -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true ^
  -p:EnableCompressionInSingleFile=true -p:WindowsAppSDKSelfContained=true ^
  -o publish/portable
```

File pendukung yang harus ikut di folder yang sama dengan exe: `zlaac.dll` (decoder suara iPhone), `msvcp140.dll`, `msvcp140_1.dll`, `vcruntime140.dll`, `vcruntime140_1.dll` (dari folder `RuntimeDeps`), dan `app.ico`.

## Yang Tidak Bisa Diotomatiskan

Beberapa langkah harus disentuh pengguna di iPhone karena iOS tidak menyediakan cara dari PC:

- Menekan Trust saat iPhone pertama kali dipercaya lewat USB.
- Menekan Allow saat iPhone meminta izin mengendalikan perangkat lewat aksesori (jika muncul).
