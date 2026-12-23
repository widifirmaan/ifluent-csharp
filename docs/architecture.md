# Struktur Aplikasi dan Siklus Hidup

Dokumen ini menjelaskan isi folder kode, class utama, apa yang terjadi saat aplikasi dibuka dan ditutup, dan di mana data disimpan.

## 1. Isi Folder `src/`

Setiap class di kode dipecah menjadi beberapa file kecil. Nama file sama dengan nama method di dalamnya. Misalnya semua yang namanya diawali `MirroringController` adalah satu class yang sama, hanya saja method-nya tersebar di banyak file.

| Folder | Isi |
|---|---|
| `src/lib/` | Protokol Apple: `Usbmux/` (daftar device USB), `Lockdown/` (pairing dan service), `RemotePairing/` (pairing nirkabel), `RemoteXpc/` dan `Tunnel/` (koneksi CoreDevice), `Ddi/` (Developer Disk Image), `Discovery/` (mDNS), `Services/` (HID, display, pasteboard, orientation) |
| `src/Services/` | `AppController` (satu class yang dipecah banyak file: state global, start, shutdown, Tailscale, preferensi, tray, loop USB) |
| `src/Pages/Onboarding/` | Alur colok USB: `OnboardingController`, dialog, reset data |
| `src/Pages/Mirroring/` | Sesi mirroring: `MirroringController`, `MirroringPage`, pencarian dan koneksi jaringan (`ConnectionWireless`), status kunci layar (`LockState`), pengiriman sentuhan dan keyboard (`InputForwarder`) |
| `src/Pages/Settings/` | Halaman Settings |
| `src/Pairing/` | `PairingFlow`: langkah-langkah provisioning lewat USB |
| `src/Clipboard/` | `ClipboardServer`, pembaca clipboard Windows, penulis folder inbox, pencegah pantulan isi |
| `src/Session/` | `IphoneSession`: satu koneksi hidup ke iPhone (tunnel dan daftar service-nya) |
| `src/Shell/` | Bagian dari jendela utama (`MainWindow`): navigasi halaman, dialog, alert, tray, ukuran jendela |
| `src/Media/` | Pemutar video (`D3D11VideoPresenter`) dan pemutar suara (`AudioOutputPresenter`) |
| `src/Controls/` | Kontrol tampilan bersama `CenterModal` |

## 2. Class Utama dan Tugasnya

| Class | Berkas | Tugas |
|---|---|---|
| `AppController` | `src/Services/AppController.cs` dan file `AppController` lainnya | Pusat aplikasi. Menyimpan semua data yang dipakai bersama (daftar iPhone tersimpan, preferensi, status Tailscale), memiliki objek untuk mirroring dan onboarding, dan menjalankan pemantau colokan USB. Saat ada bagian yang berubah, ia memberi tahu jendela lewat event agar tampilan diperbarui. |
| `OnboardingController` | `src/Pages/Onboarding/` | Menjalankan alur colok USB dari dialog Trust sampai kabel dicabut. Mencatat apakah alur sedang berjalan dan apakah pengguna menolak. |
| `PairingFlow` | `src/Pairing/` | Menyiapkan iPhone lewat USB: membuka sesi Lockdown, menyalakan Wi-Fi sync, menyalakan Developer Mode, membuat kunci RemotePairing, memasang DDI, dan membuka tunnel. |
| `MirroringController` | `src/Pages/Mirroring/` | Menjalankan satu sesi mirroring: menyambung ke iPhone, menyalakan layar, suara, sentuhan, clipboard, lalu memutus semuanya saat selesai. |
| `ConnectionWireless` | `src/Pages/Mirroring/ConnectAsync.cs` dan file `BuildPlan`, `FindTargetAsync`, `EstablishSessionAsync` | Mencari iPhone di jaringan lalu membangun koneksi terenkripsi ke iPhone. |
| `ClipboardServer` | `src/ClipboardServer.cs` dan `src/Clipboard/` | Menyalin isi clipboard dari PC ke iPhone dan dari iPhone ke PC. |
| `DeviceSecretVault` | `src/lib/Security/DeviceSecretVault.cs` | Menyimpan data per iPhone (PIN, kunci nirkabel, record pairing) dalam bentuk terenkripsi DPAPI. |
| `IphoneSession` | `src/IphoneSession.cs` dan `src/Session/` | Satu koneksi aktif ke iPhone. Menyimpan tunnel dan daftar layanan yang bisa dipanggil. |

## 3. Saat Aplikasi Dibuka

**Yang terjadi.** Aplikasi hanya boleh berjalan satu salinan. Saat dibuka, jendela utama muncul. Setelah jendela selesai dimuat, aplikasi mulai mendengarkan colokan USB, menyiapkan tray, dan mencoba menyambung ke iPhone yang pernah dipasangkan.

**Di kode.**

1. `App.OnLaunched` di `src/OnLaunched.cs` memeriksa apakah sudah ada salinan aplikasi yang berjalan (`SingleInstanceGuard`). Jika sudah, salinan baru mengirim sinyal ke salinan lama lalu keluar. Salinan lama yang menerima sinyal itu akan menampilkan jendelanya.
2. Salinan utama membuat `MainWindow` lalu menampilkannya.
3. Di constructor `MainWindow` (`src/MainWindow.xaml.cs`), aplikasi membuat `AppController`. Di sini juga semua dialog onboarding dipasang ke `AppController` (lewat record `OnboardingPrompts`), halaman Mirror dan Settings diberi referensi ke `AppController`, lalu `InstallTray` mendaftarkan tray icon.
4. Setelah menu navigasi selesai dimuat (`RootNav.Loaded` di `src/MainWindow.xaml.cs`), aplikasi memanggil `Controller.StartAsync()`.
5. `AppController.StartAsync` di `src/Services/StartAsync.cs`:
   - membuka sesi log baru (`session.log`);
   - menjalankan `RunUsbLoopAsync` di background untuk memantau colokan USB;
   - memuat daftar iPhone tersimpan dan membaca status Tailscale.

`RunUsbLoopAsync` (`src/Services/RunUsbLoopAsync.cs`) pertama memeriksa apakah sudah ada iPhone yang terpasang lewat USB. Jika ada, alur colok USB langsung dimulai. Jika tidak ada dan ada iPhone tersimpan di vault, aplikasi mencoba menyambung lewat Wi-Fi (`TryStartupSavedWifiAsync`). Setelah itu aplikasi terus mendengarkan kejadian colok dan cabut USB dari usbmuxd.

## 4. Saat Aplikasi Ditutup

**Yang terjadi.** Menutup jendela dengan tombol X tidak menutup aplikasi. Jendela hanya disembunyikan ke tray. Aplikasi benar-benar berhenti hanya lewat menu Exit di tray atau saat Windows dimatikan.

**Di kode.** Detailnya ada di [tray.md](tray.md). Ringkasnya:

1. `ExitFromTray` (`src/Shell/ExitFromTray.cs`) mengunci layar iPhone lebih dulu bila bisa, lalu menutup jendela.
2. `MainWindow_Closed` (`src/Shell/MainWindow_Closed.cs`) memanggil `Controller.ShutdownSynchronouslyOnExit` dan `Controller.DisposeAsync`.
3. `AppController.PrepareShutdownAsync` (`src/Services/PrepareShutdownAsync.cs`) menandai aplikasi sedang berhenti, membatalkan alur onboarding yang berjalan, dan membatalkan token lifetime yang dipakai semua proses background.
4. `MirroringController.ShutdownAsync` memutus sesi mirroring.
5. `AppController.DisposeAsync` (`src/Services/DisposeAsync.cs`) melepas event jaringan, menutup pemutar video, menutup log, dan menyimpan preferensi.

## 5. Thread

**Yang terjadi.** Pekerjaan yang bisa lama (menunggu iPhone, membaca stream, mengunduh DDI) berjalan di background. Tampilan hanya diubah dari thread UI.

**Di kode.**

- Thread UI: semua perubahan daftar yang ditampilkan (`ObservableCollection`), dialog, dan status. Kode background memakai `UiThread.Post`, `RunOnUi`, atau `RunOnUiAsync` untuk mengubah tampilan.
- Background (`Task.Run`): alur onboarding, pemantau USB, pembaca clipboard dari iPhone, pemantau stream video.
- Penguncian yang sering muncul:
  - `MirroringController._transitionLock`: supaya hanya satu dari connect, teardown, tray pause, atau reconnect stream yang berjalan.
  - `OnboardingController._sync`: melindungi state alur onboarding.
  - `AppController._lifetimeCts`: token yang dibatalkan saat aplikasi berhenti.

## 6. Event Antarbagian

**Yang terjadi.** Bagian-bagian aplikasi saling memberi tahu lewat event. Contoh: saat sesi mirroring berubah status, halaman Mirror memperbarui tampilannya.

**Di kode.**

| Event | Dari | Ke |
|---|---|---|
| `StateChanged` | `AppController`, `MirroringController` | `MainWindow.RefreshShellUi`, halaman |
| `BannerNotification` | `AppController.RaiseBanner` | `MainWindow.ShowBanner` |
| `PreferencesChanged` | preferensi | halaman Settings |
| `ItemSynced`, `SyncWarning`, `TransferProgressChanged` | `ClipboardServer` | `MirroringController` |
| `LocalClipboardChanged` | `WindowsClipboardBridge` | `ClipboardServer` |

## 7. Data di Folder `iFluentData`

**Yang terjadi.** Semua data aplikasi berada di folder `iFluentData` di sebelah `iFluent.exe`, sehingga aplikasi bisa dipindah atau dihapus tanpa meninggalkan sisa di folder Windows.

**Di kode.** Lokasi root dihitung oleh `AppData.Root` di `src/Services/AppData.cs`.

| File atau folder | Isi |
|---|---|
| `session.log`, `session.log.1`, `session.log.2` | Catatan aktivitas dan error |
| `settings.json` | Preferensi pengguna (misalnya volume PC, auto-mute, auto-dim) |
| `devices\*.vault.json` | Data per iPhone: PIN, kunci RemotePairing, record Lockdown. Terenkripsi DPAPI. |
| `clipboard_inbox\` | File yang dikirim dari clipboard iPhone |
| folder cache DDI | Developer Disk Image yang sudah diunduh (`DdiManager`) |

## 8. Class yang Menyentuh Protokol Apple

Class di `src/lib/` tidak mengenal UI dan bisa dipakai ulang:

| Class | Berkas | Fungsi |
|---|---|---|
| `UsbmuxClient` | `src/lib/Usbmux/UsbmuxClient.cs` | Berkomunikasi dengan usbmuxd: daftar device, dengarkan colok/cabut, baca/simpan/hapus pairing record, buka koneksi ke port di iPhone |
| `LockdownClient` | `src/lib/Lockdown/LockdownClient.cs` | Berkomunikasi dengan lockdownd: Pair, StartSession, GetValue, StartService |
| `RemotePairingClient` | `src/lib/RemotePairing/RemotePairingClient.cs` | Pair-Verify dan Pair-Setup nirkabel, membuat listener tunnel |
| `RemoteXpcClient` | `src/lib/RemoteXpc/RemoteXpcClient.cs` | Memanggil service CoreDevice lewat tunnel |
| `HidController` | `src/lib/Services/HidController.cs` | Sentuhan, keyboard, tombol volume, kecerahan, kunci layar, mengetik PIN |
| `PasteboardServiceClient` | `src/lib/Services/PasteboardServiceClient.cs` | Membaca dan menulis clipboard iPhone |
| `NotificationProxyClient` | `src/lib/Services/NotificationProxyClient.cs` | Berlangganan event dari iPhone, dipakai untuk event perubahan clipboard |
