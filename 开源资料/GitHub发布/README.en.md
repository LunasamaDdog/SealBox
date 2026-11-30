# SealBox

> A tiny Windows tool for **file encryption + extension hiding**: single EXE, no installer,
> no dependencies, fully offline. Containers carry no recognisable magic bytes, the file
> extension is yours to choose, and every legacy format stays readable.

[简体中文](README.md) · [繁體中文](README.zh-TW.md) · [English](README.en.md) · [日本語](README.ja.md)

![platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D4)
![runtime](https://img.shields.io/badge/runtime-.NET%20Framework%204.8%20(built--in)-512BD4)
![license](https://img.shields.io/badge/license-MIT-green)
![version](https://img.shields.io/badge/version-1.3.0-blue)

![UI preview](docs/preview/window.png)

---

## What it is

Private files on a cloud drive, an external disk or a shared PC usually only need one
thing: *someone else must not simply open them*. The usual answer (ZIP/RAR encryption)
has two visible problems: a **fixed magic header** that any scanner or duplicate finder
recognises, and a **fixed extension** — `.zip` already says "encrypted archive here".

SealBox removes both:

- the container holds **no plaintext constants** and is indistinguishable from random data;
- the extension is up to you (`.dat .bak .bin .png` or none) and **a wrong extension still decrypts**;
- three selectable cipher suites (AES-256-GCM / ChaCha20-Poly1305 / AES-256-CBC + HMAC-SHA256) at hundreds of MB/s on large video files;
- containers written by **v2 / v3 / v4 / v5 remain readable forever** — upgrades never lose data.

It does not do full-disk encryption, hidden volumes, networking, sync, or password recovery.

---

## Features

| Capability | Detail |
| --- | --- |
| No magic bytes | All 48 header bytes are random (the parameter block is masked); no constant matches another format |
| Any extension | The extension is cosmetic — detection is content-based; renaming never breaks decryption |
| Selectable cipher suite | Dropdown on the encrypt page: AES-256-GCM (default) / ChaCha20-Poly1305 / AES-256-CBC+HMAC-SHA256, remembered in `SealBox.ini` |
| Chunked authentication | One authenticator per 256 KB chunk (GCM/Poly1305 tag or HMAC-SHA256) → single-pass decryption, a wrong password fails on chunk 0 |
| Damage localisation | Reports exactly which chunk is broken; strict by default, optional recovery of the verified prefix |
| Three key modes | password / key file (256-bit random) / both at once (both required) |
| Size masking | Pad containers to 1/4/16 MB tiers or the next power of two to hide the real size |
| Timestamp disguise | Container timestamps can be fixed or randomised |
| Automatic restore | Original name, size and modification time are stored encrypted inside the container |
| Four UI languages | Simplified Chinese / Traditional Chinese / English / Japanese, switchable at runtime without a restart |
| Editable shortcuts | Add files / start / cancel / switch page / open output folder, with conflict detection |
| Portable | Copy the folder to any Windows PC; the EXE can be renamed freely |

---

## Quick start

1. Download `SealBox.exe` from [Releases](../../releases) (or the whole `SealBox` folder).
2. Double-click — nothing to install (only the built-in .NET Framework 4.8 is used).
3. "Encrypt" → drop files → type a password or click "Create" for a key file → optionally pick
   GCM / ChaCha20 / classic in the "Encryption method" dropdown → start.
4. "Decrypt" → drop the container → same password / same `.key` → start.

> The dropdown choice is remembered for the next run; on the command line it is `--suite gcm|chacha|aes`.
> Decryption detects the suite itself — you never tell it which one to use.

```text
family-video.mp4   →   family-video.mp4.dat
(rename .dat to .png / .txt / no extension — it still decrypts)
```

---

## Crypto design (summary)

| Stage | Choice |
| --- | --- |
| Cipher suite | One of three: AES-256-GCM (default) / ChaCha20-Poly1305 / AES-256-CBC + HMAC-SHA256 |
| Integrity | GCM and Poly1305 carry a 128-bit tag; the classic suite uses per-chunk HMAC-SHA256 Encrypt-then-MAC |
| Password KDF | PBKDF2-HMAC-SHA256, 16-byte random salt, 600k rounds by default (120k/240k selectable) |
| Key file | HKDF-SHA256 (the key file is itself a 256-bit CSPRNG secret) |
| Key separation | `encKey = HKDF(ikm, salt, "SealBox/v4/enc")`, `macKey = HKDF(ikm, salt, "SealBox/v4/mac")` |
| Implementation | Windows CNG (`bcrypt.dll`) P/Invoke only — .NET Framework has no `AesGcm`/`ChaCha20Poly1305` types; no third-party libraries and no hand-rolled primitives |

| Suite | Container | Notes |
| --- | --- | --- |
| **AES-256-GCM** (default) | v6 | Modern AEAD, NIST SP 800-38D; Windows CNG + AES-NI hardware acceleration, secrecy and integrity in one pass |
| **ChaCha20-Poly1305** | v6 | Modern AEAD, RFC 8439; no AES hardware needed, resistant to cache-timing analysis |
| **AES-256-CBC + HMAC-SHA256** | v5 | Classic per-chunk Encrypt-then-MAC; **every earlier SealBox build can still decrypt it** — pick this for old-build compatibility |

v6 containers written by either AEAD suite need **SealBox 1.3.0 or newer** to decrypt;
v5 containers from the classic suite are unaffected.

Container v6 = `48-byte header` + `N chunks`, each chunk = `ciphertext (≤256 KB, no padding)` + `16-byte tag`:

```text
0   16  random salt      16  16  IV / nonce prefix
32  16  parameter block ([0] version=6, [1] KDF mode, [2] flags, [3] suite,
        [4..7] iterations, [8..11] chunk size, [12..15] chunk count,
        XOR-masked with HKDF(salt‖iv, salt, "SealBox/v5/hdr", 16))
48  ... body: each chunk = ciphertext + 16-byte tag
        nonce = first 4 bytes of the header IV field ‖ 8-byte chunk index (big-endian)
        AAD   = header(48) ‖ chunk index(8) ‖ is-last(1)
```

Parameter-block byte `[3]` carries the suite: `2` = AES-256-GCM, `3` = ChaCha20-Poly1305.

Container v5 (classic suite) = `48-byte header` + `N chunks`, each chunk = `ciphertext (PKCS#7)` + `HMAC-SHA256(32)`:

```text
0   16  random salt      16  16  first-chunk IV
32  16  parameter block (version / KDF mode / flags / iterations / chunk size / chunk count,
        XOR-masked with a salt+iv derived stream)
48  ... body: each chunk = ciphertext + 32-byte tag over (header ‖ index ‖ isLast ‖ ciphertext)
```

v5 is **byte-for-byte unchanged** (suite byte `[3]` stays `0`), so old containers need no migration.

Full specification: [`开源资料/02-Project-and-OSS-English.txt`](开源资料/02-Project-and-OSS-English.txt).

---

## Security boundaries

**Protects against**: someone mounting your disk or opening a shared link and seeing only
random bytes; format and duplicate scanners not recognising the file; a wrong password
producing one generic message (no distinction between "wrong password" and "damaged file");
tampering and truncation always failing closed.

**Does not protect against**: brute force of a weak password (use a long passphrase or a key
file); malware or a keylogger already running on your machine; filesystem leftovers (SSD
deletes are not physical erasure, shadow copies, Recycle Bin, cloud version history);
coercion (no hidden volumes, no fake passwords).

---

## Self-test

```bat
SealBox.exe selftest                    :: 95 crypto checks (vectors, negative tests, legacy formats)
SealBox.exe flow                        :: 16 end-to-end UI checks (both AEAD suites, Japanese UI)
SealBox.exe probe --png .\docs\preview  :: layout check (bounds, overlap, text overflow)
```

Current results: `selftest 95/95`, `flow 16/16`, `probe` reports 0 problems across all
12 combinations of Simplified/Traditional Chinese/English/Japanese × 100%/125%/150%.

The checks include NIST SP 800-38A F.2.5 (CBC), the GCM spec Test Case 2, RFC 8439 §2.8.2
(ChaCha20-Poly1305), RFC 4231 (HMAC TC1–3) and RFC 5869 (HKDF TC1) vectors, plus per-suite
round-trip, tamper and wrong-password tests.

Checks that directly cover "no magic bytes / any extension":

```text
[PASS] parameter block differs on every encryption (3 samples)
[PASS] header contains no plaintext version/parameter constant (no 0401 0100 pattern)
[PASS] GCM Test Case 2 agrees with the project's independent GHASH+CTR implementation
[PASS] wrong extension (.png/.txt/no extension/.mp4) still decrypts  (4/4)
[PASS] legacy v2 / v3 / v4 / v5 containers still readable
```

---

## Build from source

```bat
build.bat
```

- Works offline; prefers the Roslyn compiler from the .NET SDK and falls back to the
  in-box `csc.exe`;
- Output: a single `SealBox.exe` (~240 KB) plus `SHA256SUMS.txt`;
- Target: .NET Framework 4.7.2+ (Windows 10 22H2 / 11 ship 4.8).

---

## Command line

```bat
SealBox.exe enc <files...> [--outdir DIR] [--ext .dat] [--pass PW | --pass-stdin]
                          [--key KEYFILE] [--pad none|1m|4m|16m|pow2] [--chunk 256k]
                          [--suite gcm|chacha|aes] [--del]
SealBox.exe dec <files...> [--outdir DIR] [--pass PW | --pass-stdin] [--key KEYFILE] [--partial]
SealBox.exe genkey [PATH] [--label TEXT]
SealBox.exe info <files...>
```

```bat
echo my-long-passphrase | SealBox.exe enc D:\data.zip --outdir D:\out --ext .dat --pass-stdin
SealBox.exe enc D:\design.psd --suite chacha --outdir D:\out
SealBox.exe enc D:\must-open-on-old-pc.bak --suite aes --outdir D:\out
SealBox.exe info D:\out\design.psd.dat   :: prints the cipher suite and container version
```

> `--suite` mirrors the UI dropdown: `gcm` = AES-256-GCM (default), `chacha` = ChaCha20-Poly1305,
> `aes` = classic AES-256-CBC + HMAC-SHA256. `--pass` stays in the shell history; in scripts use `--pass-stdin`.

---

## Repository layout

```text
SealBox/
├─ SealBox.exe            the program (single file)
├─ README.md              this document
├─ 使用说明.txt            quick guide
├─ build.bat / build.ps1  rebuild
├─ src/                   source (Core / Ui split, no third-party libraries)
├─ docs/                  UI previews and self-test reports
├─ tools/                 icon generator, ASCII preview scripts
└─ 开源资料/              tutorials, project notes, license and changelog in 4 languages
```

---

## FAQ

**Q: I forgot the password — can it be recovered?**
No. There is no backdoor and no recovery path; that is exactly why it protects you.

**Q: Does encryption damage my original file?**
No. The source is opened read-only, the container is written to a temp file and renamed,
and temp files are removed on failure.

**Q: How much bigger does the container get?**
v6 (AEAD): a fixed 48-byte header plus a 16-byte tag per chunk, with **no padding**;
v5 (classic): +72 bytes fixed (48-byte header + 24-byte field header), +32 bytes per chunk
tag, plus PKCS#7 padding. Both also store the encrypted metadata (original name, size, time).
With size masking the size is rounded up to the selected tier.

**Q: Can an older SealBox open what I encrypt today?**
AEAD (v6) containers need SealBox 1.3.0 or newer. If the other side still runs an old build,
pick "AES-256-CBC + HMAC-SHA256" (or `--suite aes`): that writes the v5 format, which every
earlier build reads. The other direction is safe — v2 / v3 / v4 / v5 containers need no
migration and open directly.

**Q: Which of the three suites should I use?**
The default AES-256-GCM is the fastest and most standard choice. Pick ChaCha20-Poly1305 when
AES hardware acceleration is absent or you prefer to avoid AES cache-timing analysis. Pick the
classic suite when old builds must be able to read the file.

**Q: Windows says "Windows protected your PC" after downloading.**
Right-click the EXE → Properties → check "Unblock". That is the normal SmartScreen prompt
for unsigned programs.

**Q: Will the UI break on a high-DPI screen?**
No. Every dimension derives from measured font height and the system scale; all four
languages are verified at 100% / 125% / 150%.

---

## License & disclaimer

Code is [MIT licensed](开源资料/LICENSE.txt) (replaceable).
This tool protects private data of your own: the password and key file are your
responsibility and cannot be recovered if lost; deletions are irreversible. Follow the
laws that apply to you.

---

## Antivirus false positives & compliance

**Antivirus false positives: after encryption this tool produces pure high-entropy data (no magic number), and it includes a feature that deletes the original file, so security software very easily flags and blocks it as ransomware. Evaluate the risk yourself and add an exclusion if you accept it.**

**Compliance & disclaimer: never use this for ransomware, theft or any other illegal purpose. By using it you accept the risk yourself; the author is not liable for any data damage or legal dispute.**

> Those two sentences are the most important paragraph in this project. Below they are expanded into concrete terms and into ways you can check the claims yourself. **Collapsed does not mean optional.**

<details>
<summary>⚠️ Click to view the security warnings and disclaimer (must read)</summary>

The code is MIT licensed (you may replace it). This tool exists to protect the privacy of your own lawful data. By using it you agree to the following terms:

### Risk of data loss (unrecoverable)

You are responsible for keeping the password and the key file safe. If the key file is lost or the password is forgotten, the data cannot be recovered — that is a property of the cryptography, not a policy.

Deleting originals with --del or the "delete source files" option cannot be undone. Always verify that decryption works before deleting anything.

### About antivirus false positives (the double-edged sword)

**High-entropy output**: because the tool uses strong encryption and deliberately removes any recognisable magic number, ciphertext looks like pure random high-entropy data.

**Behavioural profile**: the tool reads files in bulk, encrypts them in place, and can delete the originals.

**Warning**: those traits closely match modern ransomware. This tool will very likely be flagged and blocked by Windows Defender, 360, Huorong or an enterprise EDR product. If that happens, assess the risk yourself and add an exclusion; we are not responsible for interruptions caused by security software.

### Prohibited use

Never use this tool for anything that violates the laws of your jurisdiction (including, but not limited to, ransomware, data theft, or hiding illegal content).

The author accepts no liability for any direct or indirect loss, data damage or legal dispute arising from use of this tool.

### The limits of any "it is secure" claim

Although this project passes strict cryptographic self-tests and negative tests, no software engineering is free of zero-days or unknown bugs. Keep multiple backups of data that is extremely important or irreplaceable. The author is not liable for data loss caused by disk failure, system crashes or unknown bugs.

</details>

---

### If something gets blocked, check it yourself (don't just trust)

"Assess the risk yourself" needs something to assess. All of the following you can verify in a few minutes:

1. **Check the release integrity** — run `certutil -hashfile SealBox.exe SHA256` and compare the result with `SHA256SUMS.txt` in the package. A mismatch means the file was altered in transit (or you downloaded a tampered build); in that case **do not add an exclusion**.
2. **Build it from source** — `build.bat` needs only the `csc.exe` that ships with Windows: no network, no SDK install, no third-party packages. The result behaves the same as the release, and you can audit the code yourself.
3. **See what it actually touches** — no network, no registry writes, nothing in `%APPDATA%` / `%LOCALAPPDATA%` / `%ProgramData%`, no logs. The "Security boundaries" section above lists each measure, and the binary does not import `wininet` / `WinHttp` / `ws2_32` / `RegCreateKeyEx` / `EventLog`.
4. **Prove the round trip yourself** — encrypt then decrypt a file you do not care about, compare the bytes, and only then use the tool on important data — and only then consider enabling "delete source files".
5. **Narrow the automation** — as long as you do not enable "delete source files" and do not pass `--del`, the tool only reads files and writes new ones, which is both less suspicious and much cheaper if it is interrupted.
6. **Managed / corporate machines** — talk to IT or your security team and request an exception through your EDR policy. Do not quietly bypass security controls.

When you submit a false-positive report, include the Windows version, the app version, the hashes from `SHA256SUMS.txt` and of the exe itself, and the finding that the binary has no network behaviour, no persistence and no registry writes. That gets far better results than saying "it's a false positive".

---

### One-page summary (for people who only read the conclusion)

| Topic | What it means |
| --- | --- |
| Lost key / password | **permanently unrecoverable** — no backdoor, no reset |
| `--del` / "delete source files" | **irreversible** (overwriting before deletion only lowers recoverability) |
| Antivirus blocking | **likely**, because high-entropy output + bulk read/write + optional deletion overlaps with ransomware traits |
| What to do if blocked | assess it, verify hashes / build from source, then add an exclusion — or don't use it |
| Malicious use | **forbidden**; legal responsibility rests with the user |
| Really important data | keep **multiple backups**; no software is bug-free |
