# StarryDesktop

[![CI](https://github.com/Swingray350/StarryDesktop/actions/workflows/ci.yml/badge.svg)](https://github.com/Swingray350/StarryDesktop/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

現在時刻と観測地の星配置を再現して生成した疑似星空を、Windows のデスクトップ壁紙として定期的に自動更新する軽量常駐アプリです。

太陽による昼光は描画せず、昼間であっても「今まさにその方角の空にある星の配置」を深い夜空として映し出します。

## スクリーンショット

| 夏の南の空（天の川・星座線・星座名） | 冬の空（満月・木星・オリオン座周辺） |
| :---: | :---: |
| ![夏の南の空・天の川と星座](docs/images/sample-summer-milkyway.jpg) | ![冬の空・満月と木星](docs/images/sample-winter-moon-jupiter.jpg) |

## 主な機能

- **実時刻の星配置再現**：設定した緯度・経度（または都市プリセット）と現在時刻から、地方恒星時と地平座標（方位角・高度）をリアルタイム計算して投影します。
- **リアルな星の表現と天の川**：約5,000個の恒星データ（〜6等星）を用い、等級に応じたハローと B-V 色指数に基づく自然な星色を描画します。さらに NASA Deep Star Maps に基づく天の川の拡散光・暗黒帯も ON / OFF や明るさ調整付きで再現します。
- **月（実際の満ち欠け再現）と5大惑星**：その日時の月の位置と実際の満ち欠け（傾きを含め、影部分は夜空に自然に溶け込む表現）および肉眼に近い見え方の水星・金星・火星・木星・土星を描画します（それぞれ ON / OFF 可能）。
- **星座線・名称（日本語）の ON / OFF 切替**：有名星座（主要31星座）または全88星座の星座線・日本語星座名（および連動する惑星名）を、設定画面やタスクトレイメニューからワンクリックで切り替えられます。
- **マルチモニター対応**：各モニターの実解像度・物理配置・物理サイズ（EDID から自動取得）に合わせて 1 枚のシームレスなパノラマ星空として繋げて表示します。設定画面の詳細設定から「全モニターに同じ空を表示」「モニターごとに方角を分ける」モードへの切り替えや、ディスプレイ配置変更時の自動追従にも対応しています。
- **低負荷な静止画更新・Windows 自動起動・スリープ復帰追従**：1分〜60分おき（推奨：5分おき）にバックグラウンドで壁紙PNGを生成・適用するため常駐負荷はごくわずかです。設定画面を閉じると UI リソースを即時解放し、Windows 起動時の自動起動（初回起動時は既定でオン）やスリープ復帰後の自動追従にも対応しています。
- **基本設定 / 詳細設定を切り替えられるライブプレビュー付き設定画面**：普段使う項目だけに絞った「基本設定」と、緯度・経度・マルチモニター表示・仰角・視野角・有名星座絞り込み・明るさ／濃さなどを細かく調整できる「詳細設定」をボタンで切り替えながら、ライブプレビューで見た目を確認できます。

## ダウンロードと使い方（Windows ユーザー向け）

### 対応環境

- Windows 10 / 11（64bit）
- 配布版（単一実行ファイル）には必要なランタイムがすべて同梱されているため、**.NET ランタイムの事前インストールは不要**です。

### 導入手順

1. [GitHub Releases ページ](https://github.com/Swingray350/StarryDesktop/releases/latest) から最新の `StarryDesktop-vX.Y.Z-win-x64.zip` をダウンロードします。
2. 任意のフォルダ（例：`C:\Apps\StarryDesktop`）へ ZIP を展開します。
3. フォルダ内の `StarryDesktop.exe` をダブルクリックして起動します。

> **Windows SmartScreen の警告が表示された場合**  
> 本アプリは個人開発のオープンソースソフトウェアであり、商用のコード署名証明書を付与していないため、初回起動時に「Windows によって PC が保護されました」と表示される場合があります。  
> その場合は画面内の **「詳細情報」** をクリックし、表示された **「実行」** ボタンから起動できます。配布ファイルの改ざんがないか確認したい場合は、同ページにある `SHA256SUMS.txt` と比較してください。
>
> ```powershell
> Get-FileHash .\StarryDesktop-v1.2.1-win-x64.zip -Algorithm SHA256
> ```

### 常駐動作と設定操作

- 設定画面の「×」ボタンで閉じても、アプリはタスクトレイに常駐し続けます（同時に画面リソースを即時解放します）。
- 再び設定画面を開くには、タスクトレイのアイコンをクリック／ダブルクリック（または右クリック→「設定を開く...」）するか、`StarryDesktop.exe` をもう一度起動してください（既存の常駐ウィンドウが前面に表示されます）。
- タスクトレイアイコンを右クリックすると、「今すぐ星空を更新」や各表示要素（星座線・星座名/惑星名・天の川・月・惑星）の ON / OFF を直接切り替えられます。
- 初回起動時は「Windows 起動時にアプリを自動起動する」が既定でオンになります（設定画面からいつでもオン／オフを切り替えられます）。
- ウィンドウを開かずトレイ常駐のみで起動したい場合は `--minimized` を付けて起動します。
- 設定ファイル（`settings.json`）・生成された壁紙画像・ログ（`app.log`）は `%LocalAppData%\StarryDesktop` に保存されます。

### アンインストール方法

1. 設定画面で「Windows 起動時にアプリを自動起動する」のチェックを外して「保存して壁紙に反映」をクリックし（オンにしていた場合）、タスクトレイアイコンを右クリック→「終了」でアプリを終了します。
2. 展開した `StarryDesktop` フォルダと、設定データフォルダ（`%LocalAppData%\StarryDesktop`）を削除します。レジストリに残る不要な情報はありません。

## 開発者向け（ビルド・テスト・配布パッケージ作成）

### 必要環境

- Windows 10 / 11
- [.NET 10 SDK](https://dotnet.microsoft.com/)

### ビルド・テスト・開発実行

```powershell
# ビルド
dotnet build StarryDesktop.sln

# テスト実行
dotnet test tests/StarryDesktop.Tests/StarryDesktop.Tests.csproj

# 開発中の起動（ターミナルを閉じるとアプリも終了します）
dotnet run --project src/StarryDesktop.App/StarryDesktop.App.csproj

# ターミナルを閉じても常駐させたい場合（ビルド後の実行ファイルを直接起動）
Start-Process src\StarryDesktop.App\bin\Debug\net10.0-windows\StarryDesktop.exe
```

### ポータブル ZIP 作成と GitHub Releases 公開

```powershell
# ローカルで自己完結・単一ファイル版の配布 ZIP と SHA256SUMS.txt を生成（artifacts/ 配下に出力）
.\scripts\publish-release.ps1 -Version 1.2.1

# タグを push すると GitHub Actions (release.yml) がテスト後に自動で GitHub Releases へ公開します
git tag v1.2.1
git push origin v1.2.1
```

## プロジェクト構成

- `src/StarryDesktop.Core`：天文計算（赤道座標→地平座標・銀河座標変換・透視投影、月・5大惑星計算、マルチモニター配置計算）、恒星/星座/天の川データ読み込み、設定管理
- `src/StarryDesktop.Rendering`：SkiaSharp による夜空グラデーション・天の川・星・月（満ち欠け）・惑星・星座線・日本語名称レンダラー
- `src/StarryDesktop.App`：Windows タスクトレイ常駐アプリ・WPF 設定ウィンドウ・壁紙適用サービス（`IDesktopWallpaper`）・Windows 自動起動登録
- `tests/StarryDesktop.Tests`：天文計算・太陽系計算・EDID解析・マルチモニター配置・カタログ・設定・レンダリングの単体テスト
- `scripts/publish-release.ps1`：自己完結単一ファイル EXE の配布用 ZIP・SHA256SUMS 生成スクリプト

## ライセンスとサードパーティデータ

本プロジェクトのソースコードは [MIT License](LICENSE) の下で公開されています。
同梱している恒星・星座データ（`d3-celestial`）、天の川テクスチャ（NASA Deep Star Maps 2020）、および依存ライブラリ（`SkiaSharp`）の帰属表記については [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) をご覧ください。
