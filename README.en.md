# SealBox

> A tiny Windows tool for **file encryption + extension hiding**: single EXE, no installer,
> no dependencies, fully offline. Containers carry no recognisable magic bytes, the file
> extension is yours to choose, and every legacy format stays readable.

[简体中文](README.md) · [繁體中文](README.zh-TW.md) · [English](README.en.md) · [日本語](README.ja.md)

![platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D4)
![runtime](https://img.shields.io/badge/runtime-.NET%20Framework%204.8%20(built--in)-512BD4)
![license](https://img.shields.io/badge/license-MIT-green)
![version](https://img.shields.io/badge/version-1.2.0-blue)

![UI preview](docs/preview/window.png)

---

## What it is

Take back your digital sovereignty. A pure, locally-run, textbook-secure encryption tool.
Private files on a cloud drive, an external disk or a shared PC usually only need one
thing: *someone else must not simply open them*. The usual answer (ZIP/RAR encryption)
has two visible problems: a **fixed magic header** that any scanner or duplicate finder
recognises, and a **fixed extension** — `.zip` already says "encrypted archive here".

SealBox removes both:

- the container holds **no plaintext constants** and is indistinguishable from random data;
- the extension is up to you (`.dat .bak .bin .png` or none) and **a wrong extension still decrypts**;
- symmetric crypto (AES-256-CBC + per-chunk HMAC-SHA256) at hundreds of MB/s on large video files;
- containers written by **v2 / v3 / v4 remain readable forever** — upgrades never lose data.

It does not do full-disk encryption, hidden volumes, networking, sync, or password recovery.

---

## Features

| Capability | Detail |
| --- | --- |
| No magic bytes | All 48 header bytes are random (the parameter block is masked); no constant matches another format |
| Any extension | The extension is cosmetic — detection is content-based; renaming never breaks decryption |
| Chunked authentication | One HMAC per 256 KB chunk → single-pass decryption, a wrong password fails on chunk 0 |
| Damage localisation | Reports exactly which chunk is broken; strict by default, optional recovery of the verified prefix |
| Three key modes | password / key file (256-bit random) / both at once (both required) |
| Size masking | Pad containers to 1/4/16 MB tiers or the next power of two to hide the real size |
| Timestamp disguise | Container timestamps can be fixed or randomised |
| Automatic restore | Original name, size and modification time are stored encrypted inside the container |
| Three UI languages | Simplified Chinese / Traditional Chinese / English, switchable at runtime |
| Editable shortcuts | Add files / start / cancel / switch page / open output folder, with conflict detection |
| Portable | Copy the folder to any Windows PC; the EXE can be renamed freely |

---

## Quick start

1. Download `SealBox.exe` from [Releases](../../releases) (or the whole `SealBox` folder).
2. Double-click — nothing to install (only the built-in .NET Framework 4.8 is used).
3. "Encrypt" → drop files → type a password or click "Create" for a key file → start.
4. "Decrypt" → drop the container → same password / same `.key` → start.

```text
family-video.mp4   →   family-video.mp4.dat
(rename .dat to .png / .txt / no extension — it still decrypts)
```

---

## Crypto design (summary)

| Stage | Choice |
| --- | --- |
| Cipher | AES-256-CBC (CNG / AES-NI accelerated) |
| Integrity | HMAC-SHA256, per-chunk Encrypt-then-MAC, key derived separately |
| Password KDF | PBKDF2-HMAC-SHA256, 16-byte random salt, 600k rounds by default (120k/240k selectable) |
| Key file | HKDF-SHA256 (the key file is itself a 256-bit CSPRNG secret) |
| Key separation | `encKey = HKDF(ikm, salt, "SealBox/v4/enc")`, `macKey = HKDF(ikm, salt, "SealBox/v4/mac")` |

Container v5 = `48-byte header` + `N chunks`, each chunk = `ciphertext (PKCS#7)` + `HMAC-SHA256(32)`:

```text
0   16  random salt      16  16  first-chunk IV
32  16  parameter block (version / KDF mode / flags / iterations / chunk size / chunk count,
        XOR-masked with a salt+iv derived stream)
48  ... body: each chunk = ciphertext + 32-byte tag over (header ‖ index ‖ isLast ‖ ciphertext)
```

Full specification: [`开源资料/02-Project-and-OSS-English.txt`](开源资料/02-Project-and-OSS-English.txt).

---

## Security boundaries

**Protects against**: someone mounting your disk or opening a shared link and seeing only
random bytes; format and duplicate scanners not recognising the file; a wrong password
producing one generic message (no distinction between "wrong password" and "damaged file").

**Does not protect against**: brute force of a weak password (use a long passphrase or a key
file); malware or a keylogger already running on your machine; filesystem leftovers (SSD
deletes are not physical erasure, shadow copies, Recycle Bin, cloud version history);
coercion (no hidden volumes, no fake passwords).

---

## Self-test

```bat
SealBox.exe selftest                    :: 70 crypto checks (vectors, negative tests, legacy formats)
SealBox.exe flow                        :: 11 end-to-end UI checks
SealBox.exe probe --png .\docs\preview  :: layout check (bounds, overlap, text overflow)
```

Current results: `selftest 70/70`, `flow 11/11`, `probe` reports 0 problems for
Simplified/Traditional Chinese/English × 100%/125%/150%.

Checks that directly cover "no magic bytes / any extension":

```text
[PASS] parameter block differs on every encryption (3 samples)
[PASS] header contains no plaintext version/parameter constant (no 0401 0100 pattern)
[PASS] wrong extension (.png/.txt/no extension/.mp4) still decrypts  (4/4)
[PASS] legacy v2 / v3 / v4 containers still readable
```

---

## Build from source

```bat
build.bat
```

- Works offline; prefers the Roslyn compiler from the .NET SDK and falls back to the
  in-box `csc.exe`;
- Output: a single `SealBox.exe` (~200 KB) plus `SHA256SUMS.txt`;
- Target: .NET Framework 4.7.2+ (Windows 10 22H2 / 11 ship 4.8).

---

## Command line

```bat
SealBox.exe enc <files...> [--outdir DIR] [--ext .dat] [--pass PW | --pass-stdin]
                          [--key KEYFILE] [--pad none|1m|4m|16m|pow2] [--chunk 256k] [--del]
SealBox.exe dec <files...> [--outdir DIR] [--pass PW | --pass-stdin] [--key KEYFILE] [--partial]
SealBox.exe genkey [PATH] [--label TEXT]
SealBox.exe info <files...>
```

```bat
echo my-long-passphrase | SealBox.exe enc D:\data.zip --outdir D:\out --ext .dat --pass-stdin
```

> `--pass` stays in the shell history; in scripts use `--pass-stdin`.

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
+72 bytes fixed (48-byte header + 24-byte field header), +32 bytes per chunk tag, plus
PKCS#7 padding. With size masking the size is rounded up to the selected tier.

**Q: Windows says "Windows protected your PC" after downloading.**
Right-click the EXE → Properties → check "Unblock". That is the normal SmartScreen prompt
for unsigned programs.

**Q: Will the UI break on a high-DPI screen?**
No. Every dimension derives from measured font height and the system scale; verified at
100% / 125% / 150%.

---

## License & disclaimer

Code is [MIT licensed](开源资料/LICENSE.txt) (replaceable).
This tool protects private data of your own: the password and key file are your
responsibility and cannot be recovered if lost; deletions are irreversible. Follow the
laws that apply to you.
Antivirus False Positives: Because encrypted files are pure high-entropy data (no magic numbers) and the tool includes an option to delete original files, it is highly likely to be flagged and blocked by security software as ransomware. Please evaluate the risks yourself and add it to your allowlist.

Compliance & Disclaimer: Strictly prohibited for illegal purposes such as ransomware or data theft. Use at your own risk; the author assumes no responsibility for data loss or legal disputes.
<details>
<summary><b>⚠️ Click to view Security Warnings & Disclaimer (Must Read)</b></summary>
<br>

Licensed under the [MIT License](开源资料/LICENSE.txt) (replaceable). This tool is designed to protect the privacy of personal, legal data. By using this tool, you agree to the following terms:

**1. Risk of Data Loss (Unrecoverable)**
Passwords and keyfiles must be securely stored by the user. If the keyfile is lost or the password is forgotten, it is **cryptographically impossible** to recover the data. Operations that delete original files, such as using `--del`, are **irreversible**. Please ensure successful decryption testing before executing any deletion.

**2. Antivirus False Positives (The "Double-Edged Sword")**
*   **High-Entropy Characteristics**: Due to strong encryption and the deliberate removal of identifiable magic numbers, encrypted files appear as pure random, high-entropy data.
*   **Behavioral Characteristics**: The tool involves batch reading, in-place encryption, and optional deletion of original files.
*   **Warning**: These characteristics closely resemble the behavior of modern ransomware. Therefore, this tool is highly likely to be flagged as malware and blocked by Windows Defender, 360, Huorong, or enterprise EDR solutions. If this occurs, please evaluate the risk yourself and add an exception/allowlist. We are not responsible for interruptions caused by AV blocking.

**3. Prohibition of Malicious Use**
Strictly forbidden to use this tool for any activities that violate local laws and regulations (including but not limited to ransomware, data theft, maliciously hiding illegal content, etc.). The author assumes no liability for any direct or indirect losses, data damage, or legal disputes caused by the use of this tool.

**4. Boundaries of Absolute Security Guarantees**
Although this project has passed rigorous cryptographic self-tests and negative testing, there is no such thing as "zero vulnerabilities" in software engineering. Please maintain multiple backups for extremely important or unique data. The author is not responsible for data disasters caused by disk failure, system crashes, or unknown bugs.

</details>
