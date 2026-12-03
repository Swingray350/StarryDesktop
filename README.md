# StarryDesktop

現在時刻と観測地の星配置を再現して生成した疑似星空を、Windows のデスクトップ壁紙として定期的に自動更新する軽量常駐アプリです。

太陽による昼光は描画せず、昼間であっても「今まさにその方角の空にある星の配置」を深い夜空として映し出します。

## 主な機能（フェーズ1）

- **実時刻の星配置再現**：設定した緯度・経度（または都市プリセット）と現在時刻から、地方恒星時と地平座標（方位角・高度）をリアルタイム計算して投影します。
- **リアルな星の表現**：約5,000個の恒星データ（〜6等星）を用い、等級に応じたハローと B-V 色指数に基づく自然な星色を描画します。
- **星座線の ON / OFF 切替**：有名星座（主要31星座）または全88星座の星座線を、設定画面やタスクトレイメニューからワンクリックで切り替えられます。
- **低負荷な静止画更新**：数十分おき（5分〜60分）にバックグラウンドで壁紙PNGを生成・適用するため、常駐時のCPU/GPU負荷はごくわずかです。
- **ライブプレビュー付き設定画面**：観測地・見る方角（東西南北）・仰角・視野角・星の明るさ・星座線の濃さをプレビューを見ながら調整できます。

## プロジェクト構成

- `src/StarryDesktop.Core`：天文計算（赤道座標→地平座標・透視投影）、恒星/星座カタログ読み込み、設定管理
- `src/StarryDesktop.Rendering`：SkiaSharp による夜空グラデーション・星・星座線レンダラー
- `src/StarryDesktop.App`：Windows タスクトレイ常駐アプリ・WPF 設定ウィンドウ・壁紙適用サービス
- `tests/StarryDesktop.Tests`：天文計算・カタログ・レンダリングの単体テスト

## 必要環境・起動方法

- Windows 10 / 11
- [.NET 10 SDK](https://dotnet.microsoft.com/)

```powershell
# ビルド
dotnet build StarryDesktop.sln

# テスト実行
dotnet test tests/StarryDesktop.Tests/StarryDesktop.Tests.csproj

# 開発中の起動（ターミナルを閉じるとアプリも終了します）
dotnet run --project src/StarryDesktop.App/StarryDesktop.App.csproj

# ターミナルを閉じても常駐させたい場合（ビルド後の実行ファイルを直接起動）
Start-Process src\StarryDesktop.App\bin\Debug\net10.0-windows\StarryDesktop.App.exe
```

### 設定画面の再表示と常駐起動

- 設定画面の「×」ボタンで閉じても、アプリはタスクトレイに常駐し続けます。
- 再び設定画面を開くには、タスクトレイのアイコンをクリック／ダブルクリック（または右クリック→「設定を開く...」）するか、アプリをもう一度起動してください（既存の常駐ウィンドウが前面に表示されます）。
- ウィンドウを開かずトレイ常駐のみで起動したい場合は `--minimized` を付けて起動します。

## ライセンスとサードパーティデータ

本プロジェクトのソースコードは [MIT License](LICENSE) の下で公開されています。
同梱している恒星・星座データ（`d3-celestial`）および依存ライブラリの帰属表記については [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) をご覧ください。
