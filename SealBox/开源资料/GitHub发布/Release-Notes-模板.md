# SealBox v1.2.0 — 发布说明（可直接粘贴到 GitHub Release）

> 附件：`SealBox-v1.2.0.zip`（完整文件夹）、`SealBox-v1.2.0.exe`（仅主程序）、`SHA256SUMS.txt`
> 校验：`certutil -hashfile SealBox.exe SHA256`

## 简体中文

**本版重点：密文容器升级到 v5，彻底消除可识别特征。**

- 头部 48 字节里的参数块（版本 / 派生方式 / 迭代次数 / 分块大小 / 分块数）改为与「盐+IV 派生掩码」
  异或后写入，并取消明文版本字节 —— 密文中不再存在任何可被指纹识别的常量。
- 密钥派生域分离：加密密钥与认证密钥使用不同 HKDF info，并断言两者不相等。
- AES 填充改为逐块 PKCS#7，解密端严格校验。
- 恒定时间比较统一走 `CryptographicOperations.FixedTimeEquals`。
- 默认严格模式：密文损坏/截断立即失败，不产出半截文件；需要抢救时在设置里显式开启。
- 兼容：v2 / v3 / v4 旧密文全部仍可解密。
- 自检从 42 项扩展到 70 项（新增 NIST / RFC 4231 / RFC 5869 向量、域分离断言、
  11 项篡改测试、改错后缀测试、旧格式兼容）。
- 界面：修复高 DPI 文字裁切、语言切换崩溃（ContextMenuStrip 已释放）、英文按钮文字显示不全。

感谢反馈问题的用户。

## 繁體中文

**本版重點：密文容器升級為 v5，徹底消除可辨識特徵。**

- 標頭 48 位元組內的參數塊（版本／派生方式／迭代次數／分塊大小／分塊數）改為與
  「鹽＋IV 派生遮罩」互斥後寫入，並取消明文版本位元組 —— 密文中不再存在可被指紋辨識的常數。
- 金鑰派生域分離：加密金鑰與驗證金鑰使用不同 HKDF info，並斷言兩者不相等。
- AES 填充改為逐塊 PKCS#7，解密端嚴格驗證。
- 恆定時間比較統一走 `CryptographicOperations.FixedTimeEquals`。
- 預設嚴格模式：密文損壞／截斷立即失敗，不產出半截檔案；需要救援時在設定中明確開啟。
- 相容：v2 / v3 / v4 舊密文全部仍可解密。
- 自檢由 42 項擴充至 70 項（新增 NIST / RFC 4231 / RFC 5869 向量、域分離斷言、
  11 項竄改測試、改錯副檔名測試、舊格式相容）。
- 介面：修正高 DPI 文字裁切、語言切換崩潰（ContextMenuStrip 已釋放）、英文按鈕文字顯示不全。

感謝回報問題的使用者。

## English

**Highlights: the container format moves to v5 and loses every identifiable trait.**

- The 48-byte header's parameter block (version / KDF mode / iterations / chunk size / chunk count)
  is now XOR-masked with a salt+IV derived stream and the plaintext version byte is gone —
  no constant in the file can be fingerprinted any more.
- Domain-separated key derivation: encryption and authentication keys use different HKDF info
  strings, with an inequality assertion.
- AES padding is per-chunk PKCS#7 with strict validation on decrypt.
- All comparisons go through `CryptographicOperations.FixedTimeEquals`.
- Strict by default: a damaged or truncated container fails immediately and never yields a
  partial plaintext; recovery is opt-in in Settings.
- Compatibility: v2 / v3 / v4 containers remain fully readable.
- Self-test grew from 42 to 70 checks (NIST / RFC 4231 / RFC 5869 vectors, domain-separation
  assertions, 11 tamper cases, wrong-extension decryption, legacy-format compatibility).
- UI: fixed high-DPI text clipping, a language-switch crash (disposed ContextMenuStrip) and
  truncated English button labels.

Thanks to everyone who reported issues.

## 日本語

**今回のポイント：コンテナ形式を v5 に更新し、識別可能な特徴を排除しました。**

- 48 バイトヘッダのパラメータ部（バージョン／派生方式／反復回数／チャンクサイズ／チャンク数）を
  「ソルト＋IV から派生したマスク」との XOR に変更し、平文のバージョンバイトも廃止しました。
  これによりファイル内に指紋化できる定数は存在しません。
- 鍵の域分離：暗号鍵と認証鍵で異なる HKDF info を使用し、両者が一致しないことを表明。
- AES のパディングをチャンク単位の PKCS#7 に変更し、復号側で厳密に検証。
- 比較処理は `CryptographicOperations.FixedTimeEquals` に一本化。
- 既定は厳格モード：破損・切り詰めは即座に失敗し、中途半端な平文を作りません
  （復元は設定で明示的に有効化）。
- 互換性：v2 / v3 / v4 の旧コンテナも引き続き復号できます。
- 自己テストを 42 項目から 70 項目へ拡張（NIST / RFC 4231 / RFC 5869 ベクタ、域分離の表明、
  11 件の改変テスト、拡張子変更での復号、旧形式互換）。
- UI：高 DPI での文字切れ、言語切替時のクラッシュ（解放済み ContextMenuStrip）、
  英語ボタンの文字切れを修正。

問題を報告してくださった皆様に感謝します。

---

### 安装 / Install / インストール

1. 下载 zip 解压到任意目录（或直接下载 exe）。
2. 双击 `SealBox.exe`；无需安装运行时（使用 Windows 自带的 .NET Framework 4.8）。
3. 若被 SmartScreen 拦截：右键 exe → 属性 → 勾选「解除锁定」。

Requires Windows 10 22H2 / Windows 11. Portable: copy the folder anywhere.
