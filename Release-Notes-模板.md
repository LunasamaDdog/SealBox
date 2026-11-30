# SealBox v1.3.0 — 发布说明（可直接粘贴到 GitHub Release）

> 附件：`SealBox-v1.3.0.zip`（完整文件夹）、`SealBox-v1.3.0.exe`（仅主程序）、`SHA256SUMS.txt`
> 校验：`certutil -hashfile SealBox.exe SHA256`

<!--
模板使用说明（发布前请删除本注释块）
1. 确认标题与附件名中的版本号、下方四段语言内容、安装小节的版本一致。
2. 每次发版替换：版本号、日期、自检计数（现为 selftest 95 / flow 16 / probe 12 组合 0 问题）。
3. 「本版重点」一句话只在主线特性变化时保留，小版本可改为「缺陷修复 + 兼容性维护」。
4. 三张表格（加密方案 / 容器兼容 / 自检结果）在格式未变时可原样沿用，只改数字。
5. 发布前务必实跑：SealBox.exe selftest、flow、probe。
-->

**发布日期**：{{YYYY-MM-DD}}　|　**升级建议**：可直接覆盖旧 exe，无需任何数据迁移

## 简体中文

**本版重点：加密方案可选（AES-256-GCM / ChaCha20-Poly1305 / 经典方案），界面新增日语。**

**1. 三种加密方案，一个下拉切换**

- 加密页新增「加密方案（可选切换）」下拉，选择记忆在 `SealBox.ini`，命令行对应 `--suite gcm|chacha|aes`。
- **AES-256-GCM**（默认）：现代 AEAD，NIST SP 800-38D，走 Windows CNG + AES-NI 硬件加速，机密性与完整性一遍完成。
- **ChaCha20-Poly1305**：现代 AEAD，RFC 8439，不依赖 AES 硬件指令，抗缓存时序分析。
- **AES-256-CBC + HMAC-SHA256**：经典逐块 Encrypt-then-MAC，**任何更早的 SealBox 版本都能解密**，需要旧版兼容时选它。
- 实现上，AEAD 通过 Windows CNG（`bcrypt.dll`）P/Invoke 完成——.NET Framework 没有 `AesGcm`/`ChaCha20Poly1305` 类型；
  仍然零第三方库、不自研密码学原语。

| 方案 | 容器 | 说明 |
| --- | --- | --- |
| AES-256-GCM（默认） | v6 | 现代 AEAD，NIST SP 800-38D，CNG + AES-NI |
| ChaCha20-Poly1305 | v6 | 现代 AEAD，RFC 8439，无需 AES 硬件 |
| AES-256-CBC + HMAC-SHA256 | v5 | 经典 Encrypt-then-MAC，旧版通用 |

**2. 密文容器升级到 v6（v5 保持逐字节不变）**

- 新增 v6：48 字节头部 = 盐(16) + IV/nonce 前缀(16) + 掩码参数块(16)，参数块字节 `[3]` 标记方案（2 = GCM，3 = ChaCha20-Poly1305）。
- 分块体每块 = 密文（≤256 KB，无填充）+ 16 字节认证标签；`nonce = 头部 IV 前缀(4) ‖ 块号(8)`，
  `AAD = 头部(48) ‖ 块号(8) ‖ 是否末块(1)`。
- 参数块掩码沿用 v5 的 `HKDF(salt‖iv, salt, "SealBox/v5/hdr", 16)`；v5 方案字节恒为 0，格式**逐字节不变**。
- 可解密：v6 / v5 / v4 / v3 / v2。

**3. 界面新增日语**

- UI 语言现为 简体中文 / 繁體中文 / English / 日本語，设置页即时切换、无需重启。
- 整个界面、对话框与安全说明页均已翻译。

**4. 自检规模扩大**

- `selftest` 70 → **95** 项：新增 NIST SP 800-38A F.2.5（CBC）、GCM 规范 Test Case 2
  （并与项目内独立的 GHASH+CTR 实现交叉验证）、RFC 8439 §2.8.2（ChaCha20-Poly1305）、
  RFC 4231 HMAC TC1–3、RFC 5869 HKDF TC1，以及每种方案的往返 / 篡改 / 错密码测试。
- `flow` 11 → **16** 项（含两种 AEAD 走真实界面流程与日语界面重建）。
- `probe` 在 4 语种 × 3 种缩放（100%/125%/150%）共 12 种组合下 **0 问题**。
- `info` 现在会打印密文所用的加密方案。

**升级说明（务必看一眼）**

- 旧密文（v2 / v3 / v4 / v5）**无需任何迁移**，新版本直接解。
- v6 密文（GCM / ChaCha20-Poly1305）需要 **1.3.0 或更高版本**才能解密。
- 如果要给还在用旧版的人留后路，请选经典方案（或 `--suite aes`），它写的是 v5。
- 其余不变：单文件 `SealBox.exe`（约 240 KB）、只用 Win10 22H2 / Win11 自带的 .NET Framework 4.8、
  零第三方库、完全离线、不写注册表、不留日志。

感谢反馈问题的用户。

## 繁體中文

**本版重點：加密方案可選（AES-256-GCM / ChaCha20-Poly1305 / 經典方案），介面新增日語。**

**1. 三種加密方案，一個下拉切換**

- 加密頁新增「加密方案（可切換）」下拉，選擇記憶於 `SealBox.ini`，命令列對應 `--suite gcm|chacha|aes`。
- **AES-256-GCM**（預設）：現代 AEAD，NIST SP 800-38D，走 Windows CNG + AES-NI 硬體加速，機密性與完整性一遍完成。
- **ChaCha20-Poly1305**：現代 AEAD，RFC 8439，不需 AES 硬體指令，抗快取時序分析。
- **AES-256-CBC + HMAC-SHA256**：經典逐塊 Encrypt-then-MAC，**任何更早的 SealBox 版本都能解密**，需舊版相容時選它。
- 實作上，AEAD 透過 Windows CNG（`bcrypt.dll`）P/Invoke 完成——.NET Framework 沒有 `AesGcm`/`ChaCha20Poly1305` 型別；
  仍維持零第三方函式庫、不自製密碼學原語。

| 方案 | 容器 | 說明 |
| --- | --- | --- |
| AES-256-GCM（預設） | v6 | 現代 AEAD，NIST SP 800-38D，CNG + AES-NI |
| ChaCha20-Poly1305 | v6 | 現代 AEAD，RFC 8439，無需 AES 硬體 |
| AES-256-CBC + HMAC-SHA256 | v5 | 經典 Encrypt-then-MAC，舊版通用 |

**2. 密文容器升級為 v6（v5 保持逐位元組不變）**

- 新增 v6：48 位元組標頭 = 鹽(16) + IV/nonce 前綴(16) + 遮罩參數塊(16)，參數塊位元組 `[3]` 標記方案（2 = GCM，3 = ChaCha20-Poly1305）。
- 分塊體每塊 = 密文（≤256 KB，無填充）+ 16 位元組驗證標籤；`nonce = 標頭 IV 前綴(4) ‖ 塊號(8)`，
  `AAD = 標頭(48) ‖ 塊號(8) ‖ 是否末塊(1)`。
- 參數塊遮罩沿用 v5 的 `HKDF(salt‖iv, salt, "SealBox/v5/hdr", 16)`；v5 方案位元組恆為 0，格式**逐位元組不變**。
- 可解密：v6 / v5 / v4 / v3 / v2。

**3. 介面新增日語**

- UI 語言現為 简体中文 / 繁體中文 / English / 日本語，設定頁即時切換、無需重新啟動。
- 整個介面、對話方塊與安全說明頁皆已翻譯。

**4. 自檢規模擴大**

- `selftest` 70 → **95** 項：新增 NIST SP 800-38A F.2.5（CBC）、GCM 規範 Test Case 2
  （並與專案內獨立的 GHASH+CTR 實作交叉驗證）、RFC 8439 §2.8.2（ChaCha20-Poly1305）、
  RFC 4231 HMAC TC1–3、RFC 5869 HKDF TC1，以及每種方案的往返 / 竄改 / 錯密碼測試。
- `flow` 11 → **16** 項（含兩種 AEAD 走真實介面流程與日語介面重建）。
- `probe` 在 4 語系 × 3 種縮放（100%/125%/150%）共 12 種組合下 **0 問題**。
- `info` 現在會列印密文所用的加密方案。

**升級說明（務必看一眼）**

- 舊密文（v2 / v3 / v4 / v5）**無需任何移轉**，新版本直接解。
- v6 密文（GCM / ChaCha20-Poly1305）需 **1.3.0 或更新版本**才能解密。
- 若要給仍在使用舊版的人留後路，請選經典方案（或 `--suite aes`），它寫的是 v5。
- 其餘不變：單一 `SealBox.exe`（約 240 KB）、只用 Win10 22H2 / Win11 內建的 .NET Framework 4.8、
  零第三方函式庫、完全離線、不寫登錄檔、不留日誌。

感謝回報問題的使用者。

## English

**Highlights: selectable cipher suites (AES-256-GCM / ChaCha20-Poly1305 / classic) and a Japanese UI.**

**1. Three cipher suites behind one dropdown**

- The encrypt page gains an "Encryption method" dropdown; the choice is remembered in `SealBox.ini`
  and exposed on the command line as `--suite gcm|chacha|aes`.
- **AES-256-GCM** (default): modern AEAD, NIST SP 800-38D, through Windows CNG + AES-NI hardware
  acceleration — secrecy and integrity in one pass.
- **ChaCha20-Poly1305**: modern AEAD, RFC 8439, needs no AES hardware and resists cache-timing analysis.
- **AES-256-CBC + HMAC-SHA256**: classic per-chunk Encrypt-then-MAC — **every earlier SealBox build can
  still decrypt it**, so pick it when old-build compatibility matters.
- AEAD is reached through Windows CNG (`bcrypt.dll`) P/Invoke because .NET Framework has no
  `AesGcm`/`ChaCha20Poly1305` types; still zero third-party libraries and no hand-rolled cipher.

| Suite | Container | Notes |
| --- | --- | --- |
| AES-256-GCM (default) | v6 | Modern AEAD, NIST SP 800-38D, CNG + AES-NI |
| ChaCha20-Poly1305 | v6 | Modern AEAD, RFC 8439, no AES hardware needed |
| AES-256-CBC + HMAC-SHA256 | v5 | Classic Encrypt-then-MAC, readable by old builds |

**2. Container format moves to v6 (v5 unchanged, byte for byte)**

- New v6: 48-byte header = salt(16) + IV/nonce prefix(16) + masked parameter block(16); parameter-block
  byte `[3]` carries the suite (2 = GCM, 3 = ChaCha20-Poly1305).
- Each chunk = ciphertext (≤256 KB, no padding) + 16-byte tag; `nonce = 4-byte header IV prefix ‖
  8-byte chunk index`, `AAD = header(48) ‖ chunk index(8) ‖ is-last(1)`.
- The parameter block keeps v5's mask `HKDF(salt‖iv, salt, "SealBox/v5/hdr", 16)`; v5 keeps suite
  byte 0 and its layout is **byte-for-byte identical**.
- Decryptable: v6 / v5 / v4 / v3 / v2.

**3. Japanese UI**

- UI languages are now Simplified Chinese / Traditional Chinese / English / Japanese, switched instantly
  on the settings page with no restart.
- The whole UI, its dialogs and the security page are translated.

**4. Larger self-test suite**

- `selftest` 70 → **95** checks: NIST SP 800-38A F.2.5 (CBC), the GCM spec Test Case 2 (cross-checked
  against the project's independent GHASH+CTR implementation), RFC 8439 §2.8.2 (ChaCha20-Poly1305),
  RFC 4231 HMAC TC1–3, RFC 5869 HKDF TC1, plus per-suite round-trip / tamper / wrong-password tests.
- `flow` 11 → **16** checks (both AEAD suites through the real UI, plus the Japanese rebuild).
- `probe` reports **0 problems** across 4 languages × 3 scales (100%/125%/150%) = 12 combinations.
- `info` now prints the cipher suite used by a container.

**Upgrade notes (please read)**

- Old containers (v2 / v3 / v4 / v5) need **no migration** and open directly.
- v6 containers (GCM / ChaCha20-Poly1305) require **SealBox 1.3.0 or newer**.
- If old builds must be able to read the file, choose the classic suite (or `--suite aes`): it writes v5.
- Everything else is unchanged: a single `SealBox.exe` (~240 KB), only the .NET Framework 4.8 that ships
  with Windows 10 22H2 / 11, zero third-party libraries, fully offline, no registry writes, no logs.

Thanks to everyone who reported issues.

## 日本語

**今回のポイント：暗号化方式を選択可能に（AES-256-GCM / ChaCha20-Poly1305 / 従来方式）、UI に日本語を追加。**

**1. 3 つの暗号化方式をドロップダウンで切替**

- 暗号化ページに「暗号化方式（切り替え可）」のドロップダウンを追加。選択は `SealBox.ini` に記憶され、
  コマンドラインでは `--suite gcm|chacha|aes` に対応します。
- **AES-256-GCM**（既定）：現代的な AEAD、NIST SP 800-38D。Windows CNG + AES-NI で高速化し、
  機密性と完全性を 1 パスで処理します。
- **ChaCha20-Poly1305**：現代的な AEAD、RFC 8439。AES のハードウェア命令を必要とせず、
  キャッシュタイミング解析に強い方式です。
- **AES-256-CBC + HMAC-SHA256**：従来のチャンク単位 Encrypt-then-MAC。**これより前の SealBox でも
  復号できます**。旧版互換が必要な場合はこれを選んでください。
- AEAD は Windows CNG（`bcrypt.dll`）の P/Invoke で実装しています（.NET Framework に
  `AesGcm`/`ChaCha20Poly1305` 型が無いため）。第三者ライブラリは引き続きゼロ、独自実装の暗号プリミティブもありません。

| 方式 | コンテナ | 説明 |
| --- | --- | --- |
| AES-256-GCM（既定） | v6 | 現代的な AEAD、NIST SP 800-38D、CNG + AES-NI |
| ChaCha20-Poly1305 | v6 | 現代的な AEAD、RFC 8439、AES ハードウェア不要 |
| AES-256-CBC + HMAC-SHA256 | v5 | 従来の Encrypt-then-MAC、旧版でも読める |

**2. コンテナ形式を v6 に更新（v5 はバイト単位で不変）**

- 新 v6：48 バイトヘッダ = ソルト(16) + IV/nonce プレフィックス(16) + マスク済みパラメータ部(16)。
  パラメータ部のバイト `[3]` が方式を持ちます（2 = GCM、3 = ChaCha20-Poly1305）。
- 各チャンク = 暗号文（≤256 KB、パディング無し）+ 16 バイトの認証タグ。
  `nonce = ヘッダ IV プレフィックス(4) ‖ チャンク番号(8)`、`AAD = ヘッダ(48) ‖ 番号(8) ‖ 最終フラグ(1)`。
- パラメータ部のマスクは v5 と同じ `HKDF(salt‖iv, salt, "SealBox/v5/hdr", 16)`。v5 は方式バイトが 0 のままで、
  レイアウトは**バイト単位で完全に不変**です。
- 復号可能：v6 / v5 / v4 / v3 / v2。

**3. UI に日本語を追加**

- UI 言語は 简体中文 / 繁體中文 / English / 日本語 の 4 種類になりました。設定ページで即時切替でき、
  再起動は不要です。
- UI 全体、ダイアログ、セキュリティ説明ページを翻訳済みです。

**4. 自己テストを拡充**

- `selftest` 70 → **95** 項目：NIST SP 800-38A F.2.5（CBC）、GCM 仕様の Test Case 2
  （プロジェクト内の独立した GHASH+CTR 実装とクロスチェック）、RFC 8439 §2.8.2（ChaCha20-Poly1305）、
  RFC 4231 HMAC TC1–3、RFC 5869 HKDF TC1、さらに方式ごとの往復・改変・誤パスワード試験を追加。
- `flow` 11 → **16** 項目（両 AEAD を実際の UI で通す試験と日本語 UI の再構築を含む）。
- `probe` は 4 言語 × 3 スケール（100%/125%/150%）の計 12 通りで **0 件**。
- `info` がコンテナの暗号化方式を表示するようになりました。

**アップグレードの注意（必ずご確認ください）**

- 旧コンテナ（v2 / v3 / v4 / v5）は**移行不要**で、そのまま復号できます。
- v6 コンテナ（GCM / ChaCha20-Poly1305）の復号には **SealBox 1.3.0 以降**が必要です。
- 旧版でも読めるようにしたい場合は従来方式（または `--suite aes`）を選んでください。v5 形式で書き出されます。
- その他は変更なし：単一の `SealBox.exe`（約 240 KB）、Windows 10 22H2 / 11 同梱の .NET Framework 4.8 のみ、
  第三者ライブラリゼロ、完全オフライン、レジストリ書き込み無し、ログ無し。

問題を報告してくださった皆様に感謝します。

---

### 安装 / Install / インストール

1. 下载 zip 解压到任意目录（或直接下载 exe）。
2. 双击 `SealBox.exe`；无需安装运行时（使用 Windows 自带的 .NET Framework 4.8）。
3. 若被 SmartScreen 拦截：右键 exe → 属性 → 勾选「解除锁定」。

Requires Windows 10 22H2 / Windows 11. Portable: copy the folder anywhere.

> 首次使用新版加密（GCM / ChaCha20-Poly1305）：加密页「加密方案」下拉保持默认即可；
> 需要旧版兼容时切到「AES-256-CBC + HMAC-SHA256」。
> First run on the new suites: the "Encryption method" dropdown already defaults to AES-256-GCM;
> switch to "AES-256-CBC + HMAC-SHA256" when older builds must read the file.
