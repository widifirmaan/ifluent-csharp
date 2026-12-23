# Sinkronisasi Clipboard

Dokumen ini menjelaskan bagaimana salinan (copy) di PC muncul di iPhone dan salinan di iPhone muncul di PC, tanpa isi yang sama bolak-balik terus-menerus.

## Kapan Berjalan

**Yang terjadi.** Sinkronisasi clipboard menyala saat sesi mirroring tersambung dan berhenti saat sesi diputus. Selama jendela disembunyikan ke tray, sinkronisasi tetap berjalan karena koneksi ke iPhone masih hidup.

**Di kode.** `ClipboardServer` dibuat per sesi oleh `AttachClipboardLocked` (`src/Pages/Mirroring/AttachClipboardLocked.cs`) setelah HID dan stream layar siap. `StartAsync` (`src/Clipboard/StartAsync.cs`) mulai mendengarkan clipboard PC dan menjalankan `WatchIphoneAsync` di background. Jika attach pertama gagal, dicoba ulang sekali setelah 1,2 detik. `DisposeAsync` (`src/Clipboard/DisposeAsync.cs`) menghentikan semuanya saat sesi diputus.

## Menyalin dari PC ke iPhone

**Yang terjadi.** Saat pengguna menyalin teks, gambar, atau satu file di PC, isinya dikirim ke clipboard iPhone. Jika pengguna menyalin beberapa file sekaligus, aplikasi melewatinya dengan pesan.

**Di kode.**
1. Windows memberi tahu bahwa clipboard berubah. `WindowsClipboardBridge` meneruskan ke `OnLocalClipboardChanged` (`src/Clipboard/OnLocalClipboardChanged.cs`).
2. Aplikasi menunggu 55 ms agar salinan yang beruntun selesai dulu. Jika dalam 55 ms ada perubahan lagi, perubahan sebelumnya dilewati.
3. Isi clipboard dibaca oleh `CaptureCurrentAsync` di `WindowsClipboardBridge.cs` menjadi salah satu bentuk: teks, gambar, satu file, atau dilewati.
4. `PushPcPayloadAsync` (`src/Clipboard/PushPcPayloadAsync.cs`) mengirimnya ke iPhone sesuai jenisnya:
   - Teks dikirim sebagai teks biasa atau tautan web.
   - Gambar dikirim sebagai file PNG.
   - File tunggal dikirim sebagai file. File biasa yang bukan zip dibungkus zip dulu supaya bisa diterima iPhone.
5. Sebelum mengirim, aplikasi memeriksa apakah isi ini baru saja diterima dari iPhone. Jika ya, pengiriman dilewati supaya tidak memantul.
6. Setelah terkirim, isi dicatat di riwayat dan ditandai sebagai perubahan milik aplikasi sendiri.

## Menyalin dari iPhone ke PC

**Yang terjadi.** Saat pengguna menyalin teks, gambar, atau file di iPhone, isinya muncul di clipboard PC. File dan gambar disimpan dulu di folder `iFluentData\clipboard_inbox`, lalu clipboard PC menunjuk ke file itu.

**Di kode.**
1. Aplikasi berlangganan event perubahan clipboard iPhone lewat `NotificationProxyClient` (`src/Clipboard/WatchIphoneAsync.cs`). Setiap event, `CheckIphonePasteboardAsync` (`CheckIphonePasteboardAsync.cs`) membaca isi clipboard iPhone.
2. Isi dibaca lewat `PullSnapshotAsync` lalu `ExtractIphoneContentAsync` (`ExtractIphoneContentAsync.cs`) yang menghasilkan teks, gambar, atau file.
3. Jika isi tidak berubah dari yang terakhir dibaca, atau isi itu berasal dari kiriman aplikasi sendiri, langkah berhenti.
4. `ApplyIphoneContentAsync` (`ApplyIphoneContentAsync.cs`) menulisnya ke PC:
   - File dan gambar ditulis ke folder inbox lewat `ClipboardInboxWriter.WriteAtomicAsync`, lalu clipboard PC diisi path file dan pratinjau gambar.
   - Teks diisi langsung ke clipboard PC.
5. Isi dicatat di riwayat.

Jika koneksi pemantau clipboard putus, aplikasi menunggu 2 detik lalu menyambung lagi. Saat tersambung kembali, isi clipboard iPhone yang terlewat dibaca sekali.

## Mencegah Isi yang Sama Bolak-Balik

**Yang terjadi.** Tanpa pengaman, isi yang dikirim dari PC ke iPhone akan terbaca sebagai salinan baru di iPhone, lalu dikirim balik ke PC, terus-menerus. Aplikasi mengenali dan melewatinya.

**Di kode.**
- `LoopGuard` (`src/Clipboard/LoopGuard.cs`) menyimpan sidik jari isi yang baru dikirim selama 3 detik. Isi yang sama dalam jendela itu dilewati.
- `_ownChanges` (`src/Clipboard/RecordOwnChange.cs`) menyimpan ID perubahan clipboard iPhone yang disebabkan oleh kiriman aplikasi.
- `_recentHostContent` (`src/Clipboard/PruneRecentHostContentLocked.cs`) menyimpan sidik jari isi PC yang baru dikirim.

## Batas Ukuran

**Yang terjadi.** File yang terlalu besar atau folder inbox yang terlalu penuh dibatasi supaya disk tidak penuh.

**Di kode.**

| Batas | Nilai | Di kode |
|---|---|---|
| Ukuran satu file dari iPhone | 96 MB | `ClipboardInboxWriter.MaxFileSizeBytes` |
| Total isi folder inbox | 512 MB | `ClipboardInboxWriter.MaxInboxTotalBytes` |
| Umur file inbox saat aplikasi mulai sesi | 12 jam | `StartAsync` |
| Progress bar untuk transfer | lebih dari 1 MB | `ClipboardServer.ProgressOverlayThresholdBytes` |
| Jumlah item riwayat | 50 | `ClipboardServer.MaxHistoryItems` |
| Isi maksimum per item riwayat | 256 KB | `ClipboardServer.MaxHistoryPayloadBytesPerItem` |
| Total isi riwayat | 4 MB | `ClipboardServer.MaxHistoryTotalPayloadBytes` |

File ditulis ke folder inbox dengan nama sementara `.part` lalu di-rename, sehingga tidak ada file setengah jadi. Nama file yang dilarang Windows (CON, PRN, AUX, NUL, COM1 sampai COM9, LPT1 sampai LPT9) diubah. Nama yang bentrok diberi nama unik.

## Yang Ditampilkan ke Pengguna

**Yang terjadi.** Item clipboard yang berhasil disalin tercatat di riwayat dan di log. Transfer besar menampilkan progress. Masalah yang tidak menghentikan sinkronisasi dicatat ke log.

**Di kode.** `ClipboardServer` menyediakan `History`, event `ItemSynced` (diteruskan `OnClipboardItemSynced.cs` ke log dan pembaruan UI), `TransferProgressChanged` (untuk overlay progress), dan `SyncWarning` (dicatat ke log). `PushCurrentPcClipboardAsync` (`PushCurrentPcClipboardAsync.cs`) dipakai untuk mengirim isi clipboard PC saat ini atas permintaan.
