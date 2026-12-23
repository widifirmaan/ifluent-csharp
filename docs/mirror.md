# Koneksi Wi-Fi dan Mirroring

Dokumen ini menjelaskan cara aplikasi menemukan iPhone di jaringan, menyambung, menyalakan layanan (layar, suara, sentuhan, kunci layar), memulihkan stream bila terputus, dan memutus sesi.

## Kapan Koneksi Dimulai

**Yang terjadi.** Aplikasi mencoba menyambung lewat Wi-Fi pada situasi berikut: setelah kabel USB dicabut usai penyiapan, saat aplikasi dibuka dan ada iPhone tersimpan, saat pengguna menekan Reconnect, saat pengguna memilih konek Wi-Fi di Settings, atau saat jendela ditampilkan kembali dari tray ketika belum ada sesi.

**Di kode.** Semua jalur memanggil `MirroringController.ConnectWifiRecordAsync` (`src/Pages/Mirroring/ConnectWifiRecordAsync.cs`):

| Pemicu | Berkas pemanggil | Maks percobaan |
|---|---|---|
| Kabel USB dicabut setelah penyiapan | `src/Pages/Onboarding/HandleUsbDetachedAsync.cs` | 2 |
| Aplikasi dibuka tanpa USB, ada iPhone tersimpan | `src/Pages/Mirroring/TryStartupSavedWifiAsync.cs` | 1 |
| Tombol Reconnect | `src/Pages/Mirroring/ReconnectAsync.cs` | 1 |
| Tombol konek Wi-Fi di Settings | `src/Pages/Mirroring/ConnectWifiManualAsync.cs` | 1 |
| Jendela ditampilkan dari tray saat belum ada sesi | `src/Pages/Mirroring/ResumeMirrorAsync.cs` | 1 |

Hanya satu percobaan koneksi yang boleh berjalan pada satu waktu. Penanda `_connectInFlight` di `MirroringController` mencegah percobaan kedua dimulai selama yang pertama belum selesai.

## Langkah `ConnectWifiRecordAsync`

**Yang terjadi.** Aplikasi memutus sesi lama bila ada, mencari iPhone, menyambung, lalu menyalakan layanan. Jika gagal, status kembali ke Idle dan jendela menampilkan tombol Reconnect. Tidak ada dialog error terpisah.

**Di kode.**
1. Batalkan percobaan koneksi lama (`CancelInFlightConnect`), ambil `_transitionLock`.
2. `TeardownLocked(allowAutoLock: false)` memutus sesi lama tanpa mengunci iPhone.
3. Status menjadi `SearchingWifi`.
4. Jika status Tailscale belum punya iPhone yang online, baca ulang status Tailscale (timeout 2,2 detik).
5. Susun pilihan koneksi (`ConnectWirelessOptions`): apakah Tailscale boleh dipakai, apakah Tailscale dicoba lebih dulu, dan IP Tailscale mana yang dipakai.
6. Ulangi percobaan sampai `maxAttempts`: `ConnectionWireless.ConnectAsync` dengan batas waktu 24 detik per percobaan. Di antara percobaan, tunggu 1,4 detik.
7. Jika sesi didapat, pastikan alur onboarding USB tidak sedang berjalan. Jika sedang berjalan, sesi dibuang.
8. `AttachLiveServicesLocked` menyalakan layanan.
9. Catat di log: "Connected over Wi-Fi Lokal (nama iPhone)" atau "Connected over Tailscale (nama iPhone)".

## Mencari iPhone di Jaringan

**Yang terjadi.** Aplikasi mencari iPhone lewat Wi-Fi lokal, dan bila diizinkan lewat Tailscale. Urutannya mengikuti preferensi pengguna. Jika satu jalur gagal, jalur lainnya dicoba. Status di jendela menunjukkan sedang mencari lewat Wi-Fi Lokal atau Tailscale.

**Di kode.** `ConnectionWireless` (`src/Pages/Mirroring/ConnectAsync.cs`, `BuildPlan.cs`, `FindTargetAsync.cs`, `connectionLocal.cs`, `connectionTailscale.cs`, `connectionProbe.cs`):

- `BuildPlan` menentukan IP Tailscale yang dipakai, IP Wi-Fi terakhir yang diingat, dan jalur mana yang dicoba lebih dulu.
- `FindTargetAsync` mencari iPhone lewat `LocalWifiConnection` (mDNS layanan `_remotepairing._tcp.local` yang cocok dengan kunci AltIrk iPhone, ditambah probe ke IP terakhir yang diingat) atau `TailscaleConnection` (cara sama lewat IP Tailscale). Rentang port yang dipakai 49152 sampai 49172.
- Jika jalur pertama gagal dengan error jaringan dan Tailscale tersedia, jalur Tailscale dicoba.

## Membangun Koneksi

**Yang terjadi.** Setelah iPhone ditemukan, aplikasi memverifikasi bahwa iPhone masih mengenali PC ini, lalu membuat tunnel terenkripsi untuk mengirim perintah layar, suara, dan sentuhan.

**Di kode.** `EstablishSessionAsync` (`src/Pages/Mirroring/EstablishSessionAsync.cs`):
1. Konek ke port kontrol RemotePairing iPhone (batas 4 detik).
2. `RemotePairingClient.AttemptPairVerifyAsync` lalu `TryValidatePairingAsync`. Jika iPhone menolak, error: "Wireless Pair-Verify rejected by iPhone. Re-connect via USB to refresh trust."
3. Minta port tunnel baru dan kunci enkripsinya (`CreateTcpTunnelListenerAsync`).
4. Konek ke port tunnel, buka TLS dengan kunci itu (`TlsPskStream`), lakukan handshake tunnel CoreDevice (`CdTunnel.HandshakeAsync`), lalu handshake RSD (`RsdHandshake.PerformAsync`).
5. Simpan IP yang berhasil ke vault supaya penyambungan berikutnya lebih cepat.
6. Kembalikan `IphoneSession` dengan penanda transport `Wifi` atau `Tailscale`.

Total batas waktu langkah ini 22 detik.

## Menyalakan Layanan Setelah Tersambung

**Yang terjadi.** Setelah tunnel siap, aplikasi menyalakan HID (untuk sentuhan dan keyboard), stream layar dan suara, clipboard, lalu bila diatur: membunyikan suara iPhone di PC, mengecilkan volume iPhone, dan meredupkan layar iPhone. Jika iPhone terkunci dan PIN tersimpan, aplikasi membuka kuncinya otomatis dan menampilkan tulisan "Unlocking iPhone..." selama proses itu.

**Di kode.** `AttachLiveServicesLocked` (`src/Pages/Mirroring/AttachLiveServicesLocked.cs`) berurutan:
1. Batalkan bila alur onboarding USB sedang berjalan (`Onboarding.IsFlowActive`).
2. Siapkan presenter video dan status kunci.
3. Sambungkan HID (`HidController.ConnectAsync`). Jika gagal, dicatat dan dilanjutkan tanpa HID.
4. Buat `OrientationServiceClient` bila tersedia.
5. Tentukan apakah auto-unlock akan dijalankan: perlu PIN tersimpan dan HID tersedia.
6. Tandai auto-unlock berjalan (`LockState.BeginAutoUnlock`).
7. Mulai stream layar dan suara (`DisplayMediaStreamSession.StartAsync`), pasang pemantau stream (`RunDisplayLockMonitorLoopAsync`), dan minta keyframe segera (`RequestKeyframeAsync`). Jika gagal, muncul peringatan "Screen stream unavailable...".
8. Jalankan auto-unlock bila perlu (`RunAutoUnlockIfNeededAsync`), atau buang blur bila layar tidak terkunci.
9. Nyalakan clipboard (`AttachClipboardLocked`, lihat [clipboard.md](clipboard.md)).
10. Siapkan keyboard virtual di iPhone dan jalankan loop pemantau keyboard.
11. Bila `AutoForwardAudioOnConnect` aktif, mulai kirim suara iPhone ke PC (`StartAudioForwarding`).
12. Bila `AutoMuteOnConnect` aktif dan suara sudah terkirim ke PC, kecilkan volume iPhone sampai habis dengan menahan tombol VolumeDown 10 detik (`MuteIphoneAsync`).
13. Bila `AutoDimScreenOnConnect` aktif, redupkan layar iPhone sampai habis dengan menahan tombol BrightnessDown 10 detik (`DimScreenAsync`).
14. Perbarui tampilan.

**Kenapa layar sempat hitam beberapa detik setelah tersambung.** Stream video dimulai dengan P-frame, sedangkan decoder baru belum punya gambar acuan. `D3D11VideoPresenter.SubmitFrame` membuang P-frame itu dan meminta keyframe. Sebelumnya permintaan keyframe baru dikirim setelah 12 detik tanpa frame, dan status "siap" sudah menyala begitu ada frame pertama (walau frame itu dibuang), sehingga modal koneksi hilang dan mirror tampak hitam sementara sentuhan sudah berjalan. Sekarang permintaan keyframe dikirim segera saat stream mulai dan diulang tiap 500 ms sampai frame pertama benar-benar tampil, dan `_hasFirstVideoFrame` baru diset setelah `SubmitFrame` berhasil menampilkan frame (`OnVideoAccessUnitReceived.cs`).

## Kunci Layar dan Auto-Unlock

**Yang terjadi.** Aplikasi tahu kapan iPhone terkunci. Bila terkunci, layar di jendela diburamkan dan muncul tombol Unlock. Bila PIN tersimpan, saat menyambung lewat Wi-Fi aplikasi otomatis mengetikkan PIN di iPhone. Tombol Lock/Unlock di bawah jendela bisa dipakai untuk mengunci atau membuka kunci secara manual.

**Di kode.**
- Status kunci ada di `LockState` (`src/Pages/Mirroring/lockState.cs`). `IsLocked` true bila HID melaporkan layar dikunci oleh aplikasi atau stream mendeteksi layar iPhone gelap (`OnExternalBlackScreenChanged.cs`).
- `IsUnlocking` true selama auto-unlock atau unlock manual berjalan. Selama itu UI menampilkan modal "Unlocking iPhone...".
- `BeginAutoUnlock(true)` dipanggil sebelum stream dimulai. Setelah selesai, `RunAutoUnlockIfNeededAsync` (`RunAutoUnlockIfNeededAsync.cs`) mengembalikan status.
- `AutoUnlockPin.TryRunAsync` (`autoUnlockPin.cs`) memanggil `HidController.TryAutoUnlockWithPinAsync`: nyalakan layar, geser ke atas, ketik PIN.
- Tombol Lock/Unlock (`ToggleAsync.cs`, `ToggleCoreAsync.cs`): bila terkunci, jalankan unlock (PIN atau wake lalu geser); bila tidak terkunci, kunci lewat HID.

## Suara

**Yang terjadi.** Suara iPhone bisa dikirim ke speaker PC. Volume iPhone bisa dikecilkan penuh dan dikembalikan.

**Di kode.**
- `StartAudioForwarding` (`src/Pages/Mirroring/StartAudioForwarding.cs`): hanya jalan bila stream suara aktif. Menyetel volume dari preferensi lalu memulai `AudioOutputPresenter` (dekoder AAC-ELD `zlaac.dll` dan output waveOut).
- `UnforwardAudio` (`UnforwardAudio.cs`): menghentikan presenter.
- Mute menahan tombol VolumeDown selama 10 detik, unmute menahan VolumeUp 5 detik (`MuteIphoneAsync.cs`). iOS menaikkan/menurunkan volume terus-menerus selama tombol ditahan, jadi satu tahanan sudah mencapai batas. Tombol Mute iPhone sendiri hanya menurunkan volume satu langkah, jadi tidak dipakai.
- Tombol mute di jendela (`ToggleMuteAsync.cs`) memakai fungsi yang sama.

## Bila Stream Layar Terputus

**Yang terjadi.** Jika gambar berhenti mengalir, aplikasi meminta iPhone mengirim gambar kunci. Jika stream benar-benar putus, aplikasi mencoba menyambung ulang stream sampai 5 kali. Jika tetap gagal, sesi dianggap hilang dan status kembali Idle.

**Di kode.**
- `RunDisplayLockMonitorLoopAsync` (`src/Pages/Mirroring/RunDisplayLockMonitorLoopAsync.cs`) memeriksa apakah ada frame baru. Sebelum frame pertama tampil ia memeriksa tiap 250 ms dan meminta keyframe tiap 500 ms; setelah itu tiap detik, dan meminta keyframe setelah 8 detik tanpa frame.
- `AttachDisplaySessionEvents` (`AttachDisplaySessionEvents.cs`) mendengarkan event fault dari stream dan memanggil `HandleDisplayStreamLostAsync`.
- `HandleDisplayStreamLostAsync` (`HandleDisplayStreamLostAsync.cs`) mencoba `TryReconnectDisplayStreamAsync` (`TryReconnectDisplayStreamAsync.cs`) sampai 5 kali dengan jeda 5 detik.
- Jika gagal, `HandleConnectionLostAsync` (`HandleConnectionLostAsync.cs`) men-teardown sesi dan menampilkan status Error.
- `OnNetworkAvailabilityChanged` (`src/Services/OnNetworkAvailabilityChanged.cs`) juga memanggil `HandleConnectionLostAsync` bila jaringan Windows benar-benar putus.

## Memutus Sesi

**Yang terjadi.** Sesi diputus saat pengguna menekan Disconnect, saat aplikasi akan menyambung ulang, saat onboarding USB dimulai, saat aplikasi ditutup, atau saat koneksi hilang. Saat pengguna memutus sendiri atau keluar, iPhone dikunci sesuai preferensi "AutoLockScreenOnStop". Saat pemutusan otomatis lainnya, iPhone tidak dikunci.

**Di kode.** `TeardownLocked(allowAutoLock, fastShutdown)` (`src/Pages/Mirroring/TeardownLocked.cs`):
1. Reset status kunci dan status frame pertama.
2. Ambil alih dan kosongkan referensi stream layar, orientasi, HID, sesi, clipboard.
3. Buramkan tampilan, hentikan suara PC.
4. Hentikan stream layar.
5. HID: bila `allowAutoLock` true dan preferensi `AutoLockScreenOnStop` aktif, kunci iPhone; bila tidak, kembalikan kecerahan layar yang tadi diredupkan (tahan BrightnessUp 5 detik). Lalu tutup HID.
6. Tutup clipboard, orientasi, dan sesi.
7. Reset tampilan ke keadaan awal dan perbarui UI.

Parameter `allowAutoLock` artinya: bolehkan mengunci layar iPhone di akhir pemutusan. Nilainya `true` saat pengguna sengaja memutus sesi atau keluar aplikasi. Nilainya `false` saat pemutusan otomatis (sebelum connect baru, saat onboarding, saat tray gagal dilanjutkan, saat koneksi hilang), supaya iPhone tidak tiba-tiba terkunci.

Fungsi pemutus lainnya:
- `DisconnectAsync` (`DisconnectAsync.cs`): dipakai tombol Disconnect. Membatalkan koneksi dan onboarding yang berjalan, lalu `TeardownLocked(allowAutoLock: true)`.
- `TeardownForOnboardingAsync` (`TeardownForOnboardingAsync.cs`): dipakai saat onboarding USB mulai. Membatalkan koneksi yang sedang berjalan lalu `TeardownLocked(allowAutoLock: false)`.
- `ShutdownAsync` (`ShutdownAsync.cs`): dipakai saat aplikasi ditutup. `TeardownLocked(allowAutoLock: true)`.

## Saat Jendela Disembunyikan ke Tray

**Yang terjadi.** Saat jendela disembunyikan ke tray, stream layar dan suara PC dihentikan, kecerahan iPhone dikembalikan, dan volume iPhone dinaikkan kembali. Koneksi ke iPhone tetap hidup sehingga clipboard tetap berjalan. Saat jendela ditampilkan lagi, stream layar dilanjutkan. Jika koneksi ternyata sudah mati selama di tray, aplikasi memutus sesi dan menyambung ulang.

**Di kode.** `src/Pages/Mirroring/TrayPause.cs`:
- `MinimizeToTrayAsync`: hentikan stream dan suara, kembalikan kecerahan dan volume, simpan apakah suara tadi dikirim ke PC.
- `ResumeMirrorFromTrayAsync`: mulai ulang stream (batas 6 detik). Jika gagal, `TeardownLocked(allowAutoLock: false)` dan status Idle.
- `ShowFromTrayAsync` (`src/Shell/ShowFromTrayAsync.cs`) memanggil `ResumeMirrorFromTrayAsync` lalu `ResumeMirrorAsync` yang menyambung ulang bila sesi sudah tidak ada.

Detail tray ada di [tray.md](tray.md).

## Tombol dan Input

**Yang terjadi.** Sentuhan, ketikan, tombol Home, screenshot, rotate, mute, dan Lock/Unlock di jendela dikirim ke iPhone lewat HID.

**Di kode.**
- `InputForwarder` (`src/Pages/Mirroring/InputForwarder*.cs`) mengantrekan perintah HID: sentuh, keyboard, swipe, scroll.
- Tombol di bawah layar (`BtnRotateToggle_Click.cs`, `BtnMuteToggle_Click.cs`, `BtnHome_Click.cs`, `BtnScreenshot_Click.cs`, `BtnLockToggle_Click.cs`) memanggil method `MirroringController`: `RotateAsync`, `ToggleMuteAsync`, `GoHomeAsync`, `TakeScreenshotAsync`, `ToggleLockAsync`.
- `MirroringPage.RefreshUi` (`src/Pages/Mirroring/RefreshUi.cs`) memperbarui tampilan dari state `MirroringController`: modal koneksi, blur, modal unlock, progress clipboard, tombol aktif atau tidak.
