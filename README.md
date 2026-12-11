# lilToonDecalPlacer (lTDP)

> 構想段階です。設計は [docs/DESIGN.md](docs/DESIGN.md) を参照してください。

lilToon / lilToonExMain(lTEM)のMainColor 2nd・3rd・4th以降に、デカールを貼るUnityエディタ拡張です。UVの伸びを打ち消して貼ります。

- Sceneビューでメッシュの上をドラッグして位置を、ホイールで拡大率・回転を操作できます。X/Yの拡大率は、Transformのscaleのようにリンクできます。
- 元のメッシュの形を参照して、貼ったときに伸びて見えないように、テクスチャ画像を自動で作り直してマテリアルに反映します。
