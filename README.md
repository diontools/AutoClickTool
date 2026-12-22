# AutoClickTool

一定間隔でマウスをクリックする Windows 用ツールです。C# / .NET 11 / NativeAOT / Win32 API で作られており、単一の exe で動作します (.NET ランタイム不要)。

## ダウンロード

[Releases](https://github.com/diontools/AutoClickTool/releases/latest) から `AutoClickTool.exe` をダウンロードして実行してください (Windows 11 x64)。インストールは不要です。

署名していないため、初回起動時に SmartScreen の警告が表示されることがあります。

## 使い方

1. 間隔、ボタン、位置、回数を設定します。
2. `F6` (変更可) または「開始」ボタンで開始し、同じ操作で停止します。

- カーソルがこのツールのウィンドウ上にある間は、クリックを一時停止します。
- ホットキーを登録できない場合は開始できません。別のキーを選んでください。
- 管理者権限で動くアプリをクリックするには、このツールも管理者として実行してください。
- 設定は `%APPDATA%\AutoClickTool\settings.json` に保存されます。

## ビルド

.NET 11 SDK と、Visual Studio の「C++ によるデスクトップ開発」が必要です。

```
dotnet publish -c Release -o bin/publish
```

`bin/publish/AutoClickTool.exe` だけを配布できます。
