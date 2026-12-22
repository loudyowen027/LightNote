# LightNote

Notepad ringan untuk Windows, dengan tab, gambar, tabel, dan warna kode. Satu file `.exe` kecil, tanpa Electron dan tanpa library pihak ketiga.

*A lightweight native Windows notepad with tabs, images, tables, syntax colouring and an encrypted snippet store. The interface is in Indonesian.*

![Warna kode](docs/kode.png)

## Download

Ambil dari halaman [Releases](https://github.com/loudyowen027/LightNote/releases/latest):

| File | Untuk |
|---|---|
| `LightNote-Setup.exe` | Dipasang di PC, tanpa hak admin. Bisa di-uninstall dari Settings Windows. |
| `LightNote-Portable.zip` | Dibawa di flashdisk. Extract, lalu jalankan `LightNote.exe`. |

Butuh Windows 10 atau 11 (64-bit). Aplikasi ini belum punya tanda tangan digital, jadi Windows SmartScreen bisa menampilkan peringatan.

## Fitur

- **Tab** yang bisa ditarik jadi window baru atau dipindah ke window lain
- **Semua tab balik lagi** setelah ditutup atau crash, termasuk yang belum disimpan
- **Paste gambar**, dan ubah ukurannya dengan ditarik
- **Tabel** dengan sisip/hapus baris dan kolom, urutkan, filter, dan jumlah
- **Warna kode** otomatis untuk JS, Python, C#, SQL, HTML, dan lainnya
- **Kalkulator**: ketik `25.000*4=` dan hasilnya langsung muncul
- **Memory**: simpan teks yang sering dipakai, terenkripsi (`Ctrl+M`)
- Background putih, abu-abu, atau hitam (`Ctrl+1` / `Ctrl+2` / `Ctrl+3`)

![Tabel dengan filter](docs/tabel.png)

![Panel Memory](docs/memory.png)

## Keamanan

- Tidak ada koneksi internet di dalam kodenya.
- File `.rtf` dibaca ulang dari nol: hanya teks, tabel, dan gambar PNG/JPEG yang diambil. Objek tertanam, link, dan template dibuang.
- File yang dibuka dikirim ke antivirus di PC untuk di-scan, kalau antivirusnya mendukung AMSI.
- Memory dan cadangan tab dienkripsi. Versi installer memakai DPAPI (terkunci ke akun Windows). Versi portable memakai password (AES-256, PBKDF2) dan tidak dienkripsi kalau password dikosongkan.
- File yang disimpan sendiri dengan `Ctrl+S` **tidak** dienkripsi. Untuk password penting, tetap pakai password manager.

## Build sendiri

Tidak perlu Visual Studio. Jalankan `source\build.cmd`; compiler-nya sudah ada di Windows (.NET Framework 4.8).
