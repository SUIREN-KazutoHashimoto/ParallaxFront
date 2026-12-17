# Parallax Front 同梱ソフトウェアのライセンス

観戦画面には Godot Engine 4.8 stable .NET と GodotSharp 4.8.0 を使用しています。観戦画面と自己完結型の CLI には、.NET ランタイム 10.0.16 が含まれます。各ライセンスと第三者の権利表示は次のファイルに収録しています。

| 対象 | ライセンス | 第三者の権利表示 |
| --- | --- | --- |
| Godot Engine / GodotSharp | [MIT](Godot/LICENSE.txt) | [COPYRIGHT.txt](Godot/COPYRIGHT.txt) |
| Microsoft.NETCore.App | [MIT](DotNet/LICENSE.TXT) | [THIRD-PARTY-NOTICES.TXT](DotNet/THIRD-PARTY-NOTICES.TXT) |

## 取得元

- [Godot 4.8 stable](https://github.com/godotengine/godot-builds/releases/tag/4.8-stable) の .NET 版と同じソース版（`6b1d9928d`）の [LICENSE.txt](https://github.com/godotengine/godot/blob/4.8-stable/LICENSE.txt) と [COPYRIGHT.txt](https://github.com/godotengine/godot/blob/4.8-stable/COPYRIGHT.txt) を収録しています。貢献者は [AUTHORS.md](https://github.com/godotengine/godot/blob/4.8-stable/AUTHORS.md) をご覧ください。
- .NET SDK 10.0.405 に対応する [Microsoft.NETCore.App.Runtime.linux-x64 10.0.16](https://www.nuget.org/packages/Microsoft.NETCore.App.Runtime.linux-x64/10.0.16) の原文を収録しています。[Windows x64 版](https://www.nuget.org/packages/Microsoft.NETCore.App.Runtime.win-x64/10.0.16) でも、両ファイルの内容は改行コードを除いて一致します。

## 収録ファイルの SHA-256

```text
b0435e3b3e4e55238f05f4b306f30524a1b2e20147810d436eaa554fa6855c80  Godot/LICENSE.txt
6acd88cfabbcdca0e435cb90b2f90145e06bdd84231b63a420a9ee3585f1a07a  Godot/COPYRIGHT.txt
cfc21f5e8bd655ae997eec916138b707b1d290b83272c02a95c9f821b8c87310  DotNet/LICENSE.TXT
3f444ebe8821cd7f1ed6c574ac29fff8c5b13424da97f9b72894812b5c390d46  DotNet/THIRD-PARTY-NOTICES.TXT
```

## 日本語フォント

[Noto Sans CJK JP](https://github.com/notofonts/noto-cjk/tree/Sans2.004) 2.004 の Regular と Bold は、[SIL Open Font License 1.1](Noto/OFL.txt) に従い、日本語と UI 用の字形に絞ったサブセットを同梱しています。Debian の fonts-noto-cjk パッケージのコレクションから日本語書体を抽出しました。
