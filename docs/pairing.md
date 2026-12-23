# Dari Colok USB sampai Mirroring Lewat Wi-Fi

Dokumen ini menjelaskan apa yang dialami pengguna sejak iPhone dicolok USB sampai aplikasi mulai menampilkan layar iPhone lewat Wi-Fi, langkah demi langkah.

## Gambaran Singkat

1. iPhone dicolok. Aplikasi mendeteksinya dan menampilkan dialog yang meminta pengguna menekan Trust di iPhone.
2. Setelah Trust ditekan, tombol Yes di dialog aktif. Pengguna menekan Yes.
3. Aplikasi menghapus data lama yang tersimpan di PC, lalu menanyakan PIN passcode iPhone.
4. Jika Windows sedang login Tailscale, aplikasi menanyakan apakah koneksi lewat Tailscale diinginkan.
5. Aplikasi menyiapkan iPhone lewat USB supaya bisa dihubungi lewat Wi-Fi. Jika ada yang perlu dilakukan di iPhone, muncul dialog yang menjelaskan dan menyediakan tombol Retry.
6. Muncul pesan untuk mencabut kabel. Setelah dicabut, aplikasi menunggu sebentar lalu menyambung lewat Wi-Fi dan mulai mirroring.

## 1. Mendeteksi iPhone yang Dicolok

**Yang terjadi.** Aplikasi selalu mendengarkan kejadian colok dan cabut USB. Saat iPhone dicolok, aplikasi langsung tahu UDID iPhone itu dan mulai alur penyiapan.

**Di kode.** `AppController.RunUsbLoopAsync` di `src/Services/RunUsbLoopAsync.cs` membuka `UsbmuxClient.ListenAsync` dan meneruskan kejadian `Attached` ke `OnboardingController.HandleAttached` (`src/Pages/Onboarding/HandleAttached.cs`), dan `Detached` ke `HandleDetached` (`src/Pages/Onboarding/HandleDetached.cs`).

`HandleAttached` tidak memulai alur baru bila:
- pengguna sudah menolak pada colokan ini,
- alur untuk iPhone yang sama masih berjalan,
- atau alur sudah selesai dan sedang menunggu kabel dicabut.

Selain itu, alur lama (jika ada) dibatalkan dan alur baru dimulai di background dengan `RunWorkflowAsync`.

## 2. Dialog Trust

**Yang terjadi.** Dialog berjudul "iPhone Detected via USB" muncul dengan teks:

> iOS detected. Please click 'Trust' on your device.
> Do you want to reset and set up this iPhone now?

Tombol "Yes, Reset & Setup" masih abu-abu. Di iPhone, pengguna menekan Trust (jika belum pernah). Begitu Trust ditekan, tombol Yes menyala dan bisa diklik. Tombol No membatalkan semuanya.

**Di kode.**
- `PairingFlow.EnsureUsbTrustAsync` (`src/Pairing/PairingFlowEnsureUsbTrustAsync.cs`) dijalankan bersamaan dengan dialog. Ia memanggil `AcquirePairingRecordAsync` (`src/Pairing/AcquirePairingRecordAsync.cs`):
  - mencari pairing record yang sudah ada di usbmuxd;
  - jika tidak ada, mencari di folder Lockdown Windows;
  - jika tetap tidak ada, `PairViaUsbLockdownAsync` (`src/Pairing/PairViaUsbLockdownAsync.cs`) membuka port Lockdown 62078 dan mencoba Pair berulang setiap 1,2 detik sampai pengguna menekan Trust di iPhone, lalu menyimpan record ke usbmuxd.
- Dialognya ada di `ShowResetConfirmationAsync` (`src/Pages/Onboarding/ShowResetConfirmationAsync.cs`). Tombol Yes diaktifkan ketika `trustTask` selesai dengan hasil true.
- Jika pengguna menekan No, alur berhenti dan status kembali normal.

## 3. Menghapus Data Lama di PC

**Yang terjadi.** Setelah Yes, aplikasi menghapus data lama yang tersimpan di PC: daftar iPhone tersimpan, PIN, isi clipboard yang pernah diterima, preferensi, dan log.

**Di kode.** `OnboardingReset.ResetAllAsync` (`src/Pages/Onboarding/OnboardingReset.cs`) melakukan berurutan:
- mengumpulkan daftar iPhone lama dari vault;
- `Vault.ClearAllDevices()`;
- `ResetPreferencesToDefaults()`;
- mengosongkan folder `clipboard_inbox`;
- membersihkan log dan memperbarui daftar iPhone.

## 4. Dialog PIN

**Yang terjadi.** Dialog "Configure Wi-Fi Auto-Unlock PIN" meminta passcode iPhone. PIN ini dipakai agar aplikasi bisa membuka kunci layar iPhone otomatis saat menyambung ulang lewat Wi-Fi. Ada checkbox "This iPhone has no passcode" dan tombol "Skip for now".

**Di kode.** Dialog ada di `ShowPinPromptAsync` (`src/Pages/Onboarding/ShowPinPromptAsync.cs`). PIN disimpan oleh `DeviceSecretVault.SaveDevicePin` terenkripsi DPAPI.

## 5. Dialog Tailscale

**Yang terjadi.** Jika Windows sedang login ke Tailscale, dialog "Configure Tailscale Remote Access" muncul. Isinya: toggle mengaktifkan Tailscale, toggle memilih Tailscale lebih dulu daripada Wi-Fi lokal, dan pilihan iPhone di jaringan Tailscale. Semua pilihan bisa langsung diubah. Menekan Continue menyimpan pilihan.

**Di kode.** `ShowTailscaleSetupAsync` (`src/Pages/Onboarding/ShowTailscaleSetupAsync.cs`). Hasilnya disimpan lewat `AppController.UpdateTailscaleSettings` (`src/Services/UpdateTailscaleSettings.cs`).

## 6. Menyiapkan iPhone Lewat USB

**Yang terjadi.** Aplikasi melakukan beberapa hal lewat kabel: memastikan iPhone percaya pada PC, menyalakan sinkronisasi Wi-Fi, memastikan Developer Mode aktif, membuat kunci untuk koneksi nirkabel, memasang Developer Disk Image bila perlu, dan membuka tunnel. Selama proses ini status di jendela menunjukkan langkah yang sedang berjalan. Jika ada langkah yang perlu tindakan di iPhone, muncul dialog dengan tombol Retry dan Cancel.

**Di kode.** `PairingFlow.RunUsbPairingAsync` (`src/Pairing/RunUsbPairingAsync.cs`) menjalankan langkah berikut berurutan:

1. **Pairing record.** Sudah didapat pada langkah Trust.
2. **Membuka sesi Lockdown.** `OpenAuthenticatedLockdownAsync` (`src/Pairing/OpenAuthenticatedLockdownAsync.cs`) membuka port 62078 dan memanggil `StartSessionAsync`. Jika record lama ternyata ditolak iPhone, `RepairPairingAsync` menghapus record, melakukan Pair ulang, lalu membuka sesi lagi.
3. **Membaca info iPhone.** `ReadDeviceInfoAsync` membaca nama, model, versi iOS, dan ECID.
4. **Menyalakan Wi-Fi sync.** `EnableWifiSyncAsync` memanggil `EnableWifiConnections(true)` supaya iPhone tetap bisa dihubungi setelah kabel dicabut.
5. **Developer Mode.** `EnsureDeveloperModeAsync` memeriksa status; jika mati, `TryEnableDeveloperModeAsync` mencoba menyalakannya lewat service AMFI. Jika tetap mati, muncul dialog "Enable Developer Mode on iPhone" dengan instruksi.
6. **Kunci RemotePairing.** `ProvisionRemotePairingAsync` memanggil service RemotePairing di iPhone dan menjalankan Pair-Setup baru. Hasilnya (kunci identitas, AltIrk, record Lockdown) disimpan ke vault.
7. **DDI dan tunnel.** `OpenUsbTunnelAsync` memasang Developer Disk Image bila versi iOS membutuhkan (`MountPersonalizedDdiAsync`), lalu membuka CoreDevice tunnel dan melakukan handshake RSD. Untuk iOS yang memakai DDI Cryptex, langkahnya saat ini belum melakukan apa-apa.
8. Fungsi mengembalikan data iPhone.

Jika langkah di atas gagal karena perlu tindakan pengguna, error dibungkus `ActionRequiredException` berisi judul dan pesan. `RunWorkflowAsync` menampilkan dialog `ShowSetupActionRetryAsync` (`src/Pages/Onboarding/ShowSetupActionRetryAsync.cs`). Retry mengulang dari langkah 1. Cancel mengembalikan status ke Idle.

Setelah berhasil, aplikasi mencatat IP Wi-Fi iPhone bila sudah terlihat (`WifiIpDetector.TryDetectAsync`, `src/Pages/Mirroring/WifiIpDetector.cs`).

## 7. Mencabut Kabel

**Yang terjadi.** Setelah semua siap, jendela menampilkan pesan untuk mencabut kabel USB. Saat kabel dicabut, aplikasi menunggu sekitar 1,3 detik lalu menyambung ke iPhone lewat Wi-Fi dan mulai mirroring.

**Di kode.**
- `RunWorkflowAsync` memastikan USB masih terpasang, lalu menandai `_usbReadyForUnplugWifi = true` dan menampilkan status `WaitingForUsbUnplug`.
- Saat kabel dicabut, `HandleDetached` (`src/Pages/Onboarding/HandleDetached.cs`) memanggil `HandleUsbDetachedAsync` (`src/Pages/Onboarding/HandleUsbDetachedAsync.cs`):
  - memutus sisa sesi USB;
  - menunggu 1300 ms supaya iPhone sempat berpindah ke Wi-Fi;
  - memanggil `MirroringController.ConnectWifiRecordAsync` dengan maksimal 2 percobaan.
- Jika kabel dicabut sebelum semua siap, alur dibatalkan dan muncul pesan error yang meminta iPhone dicolok lagi. Ini tidak berlaku jika pengguna sendiri yang menolak.

Lanjutan koneksi Wi-Fi dijelaskan di [mirror.md](mirror.md).

## Daftar Dialog Onboarding

| Dialog | Kapan muncul | Tombol |
|---|---|---|
| iPhone Detected via USB | iPhone dicolok | Yes (aktif setelah Trust), No |
| Configure Wi-Fi Auto-Unlock PIN | Setelah reset data | Save PIN, Skip for now |
| Configure Tailscale Remote Access | Setelah PIN, jika Tailscale login | Continue |
| Setup Action Retry | Langkah USB gagal | Retry, Cancel |

Semua dialog ditampilkan satu per satu. Pengaturannya ada di `MainWindow.ShowSerializedDialogAsync` (`src/Shell/ShowSerializedDialogAsync.cs`): jika ada dialog lain yang sedang tampil, dialog baru menunggu; jika alur dibatalkan, dialog yang terbuka ikut ditutup.

## State Alur Onboarding

**Yang terjadi.** Aplikasi perlu ingat beberapa hal tentang alur yang sedang berjalan: apakah masih berjalan, iPhone mana yang sedang diproses, apakah pengguna menolak, apakah sudah siap dicabut.

**Di kode.** Semua ada di `OnboardingController` (`src/Pages/Onboarding/OnboardingController.cs` dan file di folder yang sama):

| Nama | Arti |
|---|---|
| `_flowCts` | penanda pembatalan alur yang sedang berjalan |
| `_flowTask` | tugas alur yang sedang berjalan |
| `_activeUsbDeviceId` | nomor device USB dari usbmuxd untuk iPhone saat ini |
| `_activeUsbUdid` | UDID iPhone USB saat ini |
| `_usbReadyForUnplugWifi` | alur selesai dan menunggu kabel dicabut |
| `_usbDeclinedOnCurrentPlug` | pengguna menolak atau alur dibatalkan; mencegah dialog muncul lagi sampai kabel dicabut |
| `IsFlowActive` | true selama alur berjalan. Dipakai agar koneksi Wi-Fi tidak dimulai di tengah alur. |
