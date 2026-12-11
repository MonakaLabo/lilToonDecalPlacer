# lilToonDecalPlacer (lTDP)

lilToon / lilToonExMain(lTEM)のMainColor 2nd・3rd・4th以降に、デカールを貼るUnityエディタ拡張です。UVの伸びを打ち消して貼ります。

UVの形とメッシュの形が違う(UVが潰れている・歪んでいる)と、lilToonのデカールはメッシュ上で伸びて見えます。このツールは、元のメッシュを参照してテクスチャ画像を自動で作り直し、メッシュ上で伸びて見えないように貼ります。

![テスト結果](docs/images/test_result.png)

*UVをわざと歪ませた面(チェッカー模様が歪んでいる)でも、デカールは元の形で表示されます。左上から順に lilToon 2nd / lTEM 4th(回転・縦横比変更あり) / 球 / SkinnedMeshRenderer(回転・スケールあり)。*

コードの作成にはAIを利用しています。ご了承の上、ご利用ください。

## 動作条件

- lilToon 2.4.0以上(lilToonExMainの4th以降の枠にも対応)
- Unity 2022.3(VRChat SDKの推奨バージョン)
- MeshRenderer / SkinnedMeshRenderer

## 使い方

1. 次のどれかで、ウィンドウを開きます。
   - **Tools/MonakaLabo/lilToonDecalPlacer**
   - Projectでマテリアルを右クリックして **MonakaLabo/Place decal (lilToonDecalPlacer)**
   - Rendererコンポーネントの右クリックメニューから **Place decal (lilToonDecalPlacer)**
2. **Renderer**、**マテリアル**、**枠**(Main Color 2nd / 3rd / 4th …)を選び、**画像**に貼りたい画像を指定します。
3. **Sceneで配置・編集**を押して、Sceneビューで操作します。

   | 操作 | 動作 |
   |---|---|
   | クリック / ドラッグ | 位置 |
   | ホイール | 拡大縮小 |
   | Shift + ホイール | 回転 |
   | Ctrl + ホイール / Alt + ホイール | Xだけ / Yだけ拡大縮小(リンクOFFのとき) |

   大きさ・回転・投影の深さは、ウィンドウの数値でも変えられます。大きさの🔗ボタンで、XとYの拡大率をリンクできます(Transformのscaleと同じです)。

   編集中は、そのRendererにだけ仮の表示をしています。**確定するまで、マテリアルは書き換えません。**

4. **確定(ベイクしてマテリアルに反映)** を押すと、マテリアルと同じフォルダに次の2つを保存し、マテリアルの枠に設定します。
   - `<マテリアル名>_<枠>_Decal.png`:焼いたテクスチャ
   - `<マテリアル名>_<枠>_Decal.asset`:設定ファイル。ウィンドウの**設定ファイル**に入れるか、Projectで選択すると、もう一度編集できます。

## しくみ

1. デカールを、メッシュの表面(3D)に置きます。
2. メッシュをUV空間に描画しながら、各テクセルが「メッシュ上のどこにあるか」を計算し、その位置にあたる元画像の色を拾って焼きます。焼けた画像は、UVの歪みを打ち消すように歪んでいます。

   ![焼いたテクスチャの例](docs/images/baked_example.png)

3. デカールがかかった範囲だけを切り出してテクスチャにし、lilToonのデカール設定(`_ST`)をその範囲に合わせます。

詳しくは [docs/DESIGN.md](docs/DESIGN.md) を参照してください。

## 注意

- 確定したあとに、lilToonのInspectorでその枠の位置・拡大率・回転を変えると、補正がずれます。調整はこのツールでやり直してください。
- 左右で同じUVを共有しているメッシュ(ミラーUV)では、片側に貼るともう片側にも出ます。
- 強い曲面では、端が少し伸びます(平面に投影するため)。
- デカール1つにつき、マテリアルの枠を1つと、テクスチャを1枚使います。
- lilToonExMainの枠に貼る場合、縁をくっきり表示するにはlilToonExMainの最新版(異方性フィルタ対応)が必要です。
- 本ツールを利用して発生したいかなる損害において、作者は責任を負いません。自己責任の下でご利用ください。

## テスト

`Tests~/LtdpTest.cs` をテスト用プロジェクトの `Assets/.../Editor/` に置き、バッチモードで実行すると、上の画像を出力します。

```
Unity.exe -batchmode -projectPath <project> -executeMethod LtdpTest.Run -ltdpOut <出力フォルダ> -logFile <ログ>
```

## ライセンス

MIT
