# Jendela, Tray Icon, dan Keluar Aplikasi

Dokumen ini menjelaskan apa yang terjadi saat pengguna menekan tombol X, minimize, membuka kembali jendela dari tray, atau keluar aplikasi.

## Perilaku Dasar

**Yang terjadi.**

- Minimize biasa: tidak ada efek khusus. Mirroring berjalan seperti biasa.
- Menekan X: jendela hilang ke tray. Mirroring berhenti sementara (layar dan suara PC berhenti), tetapi koneksi ke iPhone dan clipboard tetap hidup.
- Klik kiri ikon tray atau pilih Show: jendela muncul lagi, mirroring dilanjutkan.
- Klik kanan ikon tray: muncul menu Show dan Exit.
- Exit: layar iPhone dikunci bila bisa, lalu aplikasi benar-benar berhenti dan semua koneksi ditutup.

```mermaid
stateDiagram-v2
    [*] --> Terlihat: aplikasi dibuka
    Terlihat --> DiTray: tekan X, jendela disembunyikan
    DiTray --> Terlihat: klik tray atau menu Show atau buka aplikasi lagi
    DiTray --> Berhenti: menu Exit atau Windows dimatikan
    Terlihat --> Berhenti: menu Exit
    Berhenti --> [*]
```

## Ikon Tray Dipasang Saat Jendela Dibuat

**Yang terjadi.** Saat aplikasi dibuka, ikon tray muncul di area notifikasi Windows. Ikon memakai gambar yang sama dengan ikon aplikasi.

**Di kode.** `MainWindow` constructor memanggil `InstallTray` (`src/Shell/InstallTray.cs`). Fungsi itu mengambil handle jendela, membuat `TrayIcon` (`src/Services/TrayIcon.cs`), lalu menyambungkan event:
- klik kiri tray atau menu Show memanggil `ShowFromTrayAsync`;
- menu Exit memanggil `ExitFromTray`;
- clipboard Windows berubah, jendela diberi tahu lewat `Mirror.NotifyClipboardUpdatedFromWindowHook`;
- Windows sedang dimatikan memanggil `ShutdownSynchronouslyOnExit`.

`TrayIcon` memasang dirinya sebagai pemroses pesan jendela (`WindowProcHook.cs`) untuk menerima klik tray, perubahan clipboard, dan permintaan shutdown dari Windows. Menu klik kanan dibuat di `ShowTrayContextMenu.cs`.

## Menekan X

**Yang terjadi.** Jendela tidak ditutup, melainkan disembunyikan. Sebelum disembunyikan, aplikasi menghentikan kiriman layar dan suara, mengembalikan kecerahan layar iPhone, dan mengembalikan volume iPhone.

**Di kode.** `AppWindow_Closing` (`src/Shell/AppWindow_Closing.cs`) membatalkan penutupan lalu memanggil `HideToTrayAsync` (`src/Shell/HideToTrayAsync.cs`). Fungsi itu memanggil `MinimizeToTrayAsync` (`src/Pages/Mirroring/TrayPause.cs`) lalu menyembunyikan jendela dengan `ShowWindow(SW_HIDE)`.

`MinimizeToTrayAsync`:
1. Menghentikan stream layar dan suara PC.
2. Mengembalikan kecerahan layar iPhone bila tadi diredupkan.
3. Menaikkan volume iPhone bila tadi dikecilkan.
4. Mengingat apakah suara tadi dikirim ke PC, lalu mengosongkan tampilan.

## Menampilkan Jendela Lagi

**Yang terjadi.** Saat ikon tray diklik atau menu Show dipilih, jendela muncul lagi. Bila koneksi masih hidup, layar iPhone langsung tampil lagi. Bila koneksi sudah mati selama di tray, aplikasi memutus sesi lalu menyambung ulang lewat Wi-Fi.

**Di kode.** `ShowFromTrayAsync` (`src/Shell/ShowFromTrayAsync.cs`) menampilkan jendela, memanggil `ResumeMirrorFromTrayAsync` (`TrayPause.cs`), lalu `ResumeMirrorAsync` (`src/Pages/Mirroring/ResumeMirrorAsync.cs`).

- `ResumeMirrorFromTrayAsync` mencoba memulai stream lagi (batas 6 detik). Jika berhasil, mirroring lanjut. Jika gagal, sesi di-teardown tanpa mengunci iPhone dan status menjadi Idle.
- `ResumeMirrorAsync` hanya bertindak bila sesi sudah tidak ada. Ia menyambung ulang ke iPhone tersimpan lewat Wi-Fi.

Jika pengguna membuka aplikasi sekali lagi padahal aplikasi sudah berjalan di tray, salinan baru mengirim sinyal ke salinan lama (`OnLaunched.cs`, `SingleInstanceGuard`). Salinan lama lalu menampilkan jendelanya.

## Keluar Aplikasi

**Yang terjadi.** Dari menu Exit, aplikasi mengunci layar iPhone bila memungkinkan, lalu menutup jendela dan seluruh koneksi: mirroring, clipboard, log, dan tray icon.

**Di kode.**
1. `ExitFromTray` (`src/Shell/ExitFromTray.cs`) menghapus tray icon, memanggil `Mirror.LockBeforeExitAsync` (`src/Pages/Mirroring/LockBeforeExitAsync.cs`) untuk mengunci layar iPhone, lalu menutup jendela.
2. `MainWindow_Closed` (`src/Shell/MainWindow_Closed.cs`) melepas event dan tray, lalu memanggil `Controller.ShutdownSynchronouslyOnExit` dan `Controller.DisposeAsync`.
3. `PrepareShutdownAsync` (`src/Services/PrepareShutdownAsync.cs`) menandai aplikasi berhenti, membatalkan alur onboarding yang berjalan, membatalkan token yang dipakai semua proses background, memanggil `Mirror.ShutdownAsync` untuk memutus sesi, lalu menghentikan pemantau USB.
4. `DisposeAsync` (`src/Services/DisposeAsync.cs`) melepas event jaringan, menutup pemutar video, menyimpan preferensi, dan menutup log.

## Saat Windows Dimatikan

**Yang terjadi.** Bila Windows meminta semua aplikasi berhenti, aplikasi ikut berhenti dan menyelesaikan penutupan sebelum Windows mematikannya.

**Di kode.** Pesan `WM_QUERYENDSESSION` dan `WM_ENDSESSION` ditangani `WindowProcHook.cs`. Bila Windows mengonfirmasi sesi berakhir, `InstallTray` menandai aplikasi akan keluar lalu memanggil `ShutdownSynchronouslyOnExit(2200)`.

## Pindah Halaman

**Yang terjadi.** Jendela punya dua halaman: Mirror & Control dan Settings. Pindah halaman tidak memengaruhi koneksi.

**Di kode.** `ShowPage` (`src/Shell/ShowPage.cs`) menyembunyikan dan menampilkan halaman. Halaman yang ditinggalkan dipanggil `OnHidden` (mirror menghentikan scroll sentuh yang sedang berjalan, settings menghentikan polling Tailscale), halaman yang ditampilkan dipanggil `OnShown` (settings membaca ulang preferensi).

## Pesan Peringatan dan Info

**Yang terjadi.** Info dan pesan sukses muncul di strip bawah jendela dan tidak menghalangi. Peringatan dan error muncul sebagai modal di tengah jendela yang harus ditutup dengan OK. Dialog onboarding selalu tampil satu per satu.

**Di kode.**
- `AppController.RaiseBanner` memicu event yang ditangani `MainWindow.ShowBanner` (`src/Shell/ShowBanner.cs`).
- Sukses dan info masuk ke `StatusInfoBar`. Peringatan dan error masuk antrean lalu ditampilkan oleh `PresentCenterAlert` (`src/Shell/PresentCenterAlert.cs`) di `CenterAlertModal`. Judulnya mengikuti isi pesan: "Connection Lost", "Unable to Connect", atau "Alert". Untuk pesan soal usbmuxd dan HEVC disediakan tombol sekunder untuk membuka halaman unduhan.
- Dialog onboarding lewat `ShowSerializedDialogAsync` (`src/Shell/ShowSerializedDialogAsync.cs`) dijamin hanya satu yang tampil. Saat dialog tampil, modal alert di tengah dikosongkan sementara dan pesannya dikembalikan ke antrean setelah dialog ditutup.
