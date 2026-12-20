# Nonand2 Inflation

**[ダウンロード](../../releases)** ｜ [入れ方](#入れ方) ｜ [設定](#設定) ｜ [ゲームの Steam ページ](https://store.steampowered.com/app/3942480/)

**English:** Unofficial number-inflation mod (prototype, BepInEx plugin: HP, SAN, attack and damage grow with level) for the single-player Steam game *The NOexistenceN of Morphean Paradox : The Forest of Silver Shallots* (不/存在的逐梦者：银葱之森, app ID 3942480). Documentation is in Japanese.

『存在/しない逐夢者：銀葱の森』の戦闘数値を、崩壊:スターレイルのようにインフレさせる BepInEx 6 (IL2CPP) プラグインです。
敵も味方も HP・SAN・攻撃力・ダメージが大きくなり、レベルが上がるほど伸びます。

非公式のツールです。ゲームの開発元・販売元とは関係ありません。

## 状態

**0.2.0 は試作版です。** ゲームが起動し、すべてのフック（42 個）がエラーなく入るところまでは確認しましたが、
戦闘中の実際の数値、6～8 桁になったときの表示、バランスはまだ確認できていません。
セーブデータには何も書き込まないので、合わなければ DLL を消すだけで元に戻ります。

## ダウンロード

ビルド済みファイルは [Releases](https://github.com/ymd3bro/nonand2-inflation/releases) の `nonand2-inflation-*.zip` です。

## 入れ方

**必要なもの**

| 必要なもの | ダウンロード |
| --- | --- |
| ゲーム本体（Steam 版） | [Steam ストアページ](https://store.steampowered.com/app/3942480/) |
| BepInEx 6（IL2CPP / Windows x64 版） | [BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793+dbc82f0.zip](https://builds.bepinex.dev/projects/bepinex_be/793/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793%2Bdbc82f0.zip)（直接ダウンロード、約 34 MB） |
| この MOD | [Releases](https://github.com/ymd3bro/nonand2-inflation/releases) の `nonand2-inflation-*.zip` |

BepInEx のほかのビルドは[公式の一覧](https://builds.bepinex.dev/projects/bepinex_be)にあります（`BepInEx-Unity.IL2CPP-win-x64-` で始まる zip を選びます）。
開発時の環境は BepInEx 6.0.0-be.793、Unity 2022.3.62f2 です。

1. ゲームフォルダに BepInEx 6 (IL2CPP 版) を導入し、一度ゲームを起動して終了する。
2. `Nonand2Inflation.dll` を `<ゲームフォルダ>\BepInEx\plugins\` に置く。

外すときは、このファイルを削除します。

### 起動時に出る黒い画面（BepInEx のコンソール）を消す

BepInEx を入れると、ゲームの起動時に、ログを表示する黒い画面（コンソール）が一緒に開きます。出したくないときは、
`<ゲームフォルダ>\BepInEx\config\BepInEx.cfg` をメモ帳で開き、`[Logging.Console]` の `Enabled` を `false` にします。

```ini
[Logging.Console]
Enabled = false
```

- コンソールを消しても、ログは `<ゲームフォルダ>\BepInEx\LogOutput.log` に残ります。
- `BepInEx.cfg` は、BepInEx を入れてゲームを一度起動すると作られます。BepInEx を入れ直すと、この設定は元（表示する）に戻ります。
- コンソールに赤い字で出る `A scripted object ... has a different serialization layout when loading` は、ゲーム自身が毎回出しているもので、MOD とは関係ありません。

## 何が変わるか

戦闘キャラごとに倍率 `F = BaseMultiplier × GrowthPerLevel ^ (レベル − 1)` を持ちます。

| 対象 | 扱い |
|---|---|
| 最大HP・最大SAN・攻撃力・防御力 | そのキャラの F 倍 |
| ダメージ・回復・シールド | 攻撃力や最大HPから計算されるので、そのまま F 倍になる |
| スキルに直接書かれた固定値（「200＋最大HPの10%」の 200、SAN回復 40 など） | 発動者の F 倍 |
| スキルの SAN 消費（固定値ぶん） | 使用者の F 倍 |
| 探索イベントの固定 HP/SAN ダメージ、アイテムの SAN+150 | 受ける側の F 倍 |
| 割合の効果（◯%上昇、最大HPの◯%回復、出血・毒など） | 変更なし（元から割合） |

既定値（×100、1レベルごとに +12%）での目安（計算値）:

| レベル | 倍率 | 味方HPの目安 | 100%攻撃1発の目安 |
|---|---|---|---|
| 1 | ×100 | 約 36,000 | 約 2,700 |
| 15 | ×489 | 約 20万 | 約 15,000 |
| 30 | ×2,675 | 約 140万 | 約 11万 |
| 45 | ×14,640 | 約 1,000万 | 約 74万 |

戦闘中に飛び出すダメージ・回復の数字は `1,234,567` のように桁区切りで表示します
（ゲームの数字フォントにカンマがない場合は自動で区切りなしのままになります）。

### レベルの決め方

- 味方: 実際のレベル。
- 敵: ゲームのデータでは大半が「Lv1」で、強さは個別のステータスで決まっています。そこで
  「主人公が同じステータス合計になるレベル」を敵のレベルとして使います。
  ただし主人公のレベル ±`MaxLevelGap`（既定 3）の範囲に収めます。
  格下の敵には有利に、格上の敵（ボスなど）には不利になりますが、差は最大で約 1.4 倍です。

## 設定

`BepInEx\config\com.ymd3bro.nonand2.inflation.cfg`（一度起動すると作られます。変更後はゲームを再起動）

| 項目 | 既定 | 意味 |
|---|---|---|
| `Scale.BaseMultiplier` | 100 | Lv1 時点の倍率 |
| `Scale.GrowthPerLevel` | 1.12 | 1レベルごとの追加倍率。1 にするとレベルで伸びない |
| `Scale.LevelCap` | 50 | これより上のレベルは同じ扱い。ゲームは数字を 32 ビット整数で表示するので、最大倍率（Base × Growth^(LevelCap−1)）は 3 万程度までにしてください |
| `Display.ThousandsSeparators` | true | ダメージ・回復の数字を桁区切りで表示 |
| `Enemies.MaxLevelGap` | 3 | 敵レベルを主人公 ± この範囲に収める。0 = 常に同レベル（バランスは原作どおりで数字だけ大きい）、-1 = 無制限 |
| `Enemies.LevelBonus` | 0 | 敵レベルに足す値。上げると敵が強く、下げると弱くなる |
| `Enemies.LevelFromAttributes` | true | false にすると戦闘データに書かれたレベルを使う |
| `General.Enabled` | true | false で無効 |

## 注意

- 探索（ダンジョン）の途中で導入・削除・倍率変更をしないでください。探索中の現在HP/SANは数値のまま
  保存されるため、途中で倍率が変わると HP が極端に少なく（または満タンに）見えます。拠点に戻ってからどうぞ。
- 戦闘外のステータス画面（キャラクター一覧など）は元の数値のままです。膨らむのは戦闘と探索中の数値です。
- スキル説明文の数字は書き換えません（「200＋最大HPの10%」の 200 は実際には 200 × 倍率）。
- シングルプレイ用です。使用は自己責任で、セーブデータのバックアップをおすすめします。

## ビルド

[.NET SDK（8 以降）](https://dotnet.microsoft.com/ja-jp/download)の C# コンパイラを使います。インターネットからの取得はありません。

```powershell
.\build.ps1 -GameDir 'D:\SteamLibrary\steamapps\common\nonand2'
```

`-GameDir` には BepInEx を導入済みで一度起動したゲームフォルダを指定します。成果物は `build\` に出ます。
SDK が PATH に無い場合は `-Dotnet 'C:\path\to\dotnet.exe'` を付けます。

## 更新履歴

- **0.2.0** … 最初の公開版（試作）。Lv1 で ×100、1 レベルごとに +12%。ダメージ数字の桁区切り表示。

## 関連

同じゲーム用の MOD です。それぞれ独立していて、片方だけでも使えます。

- [nonand2-dialog-keys](https://github.com/ymd3bro/nonand2-dialog-keys) … 会話の選択肢を数字キーで選ぶ、キー設定、敵レベルや依頼の推奨Lv の表示などのプラグイン
- [nonand2-trainer](https://github.com/ymd3bro/nonand2-trainer) … シングルプレイ用のトレーナー
- [nonand2-jp-patch](https://github.com/ymd3bro/nonand2-jp-patch) … 非公式の日本語化パッチ
- [nonand2-portraits](https://github.com/ymd3bro/nonand2-portraits) … 会話の立ち絵を自分で用意した画像に差し替える MOD（試作版）
