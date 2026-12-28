# 室内地板材质

将对应的 ShaderMaterial 赋给地板 Sprite2D 的 Material。所有预设共用
[`floor_tile_density.gdshader`](../floor_tile_density.gdshader)，只重排纵向纹样。
更改共享预设会影响所有引用它的地板。单独调整某个房间时，先把材质设为唯一。

| 贴图 | 预设 | 砖高约为原来的 |
| --- | --- | --- |
| 地板new.png | B_grid | 78% |
| 地板.png | B_grid_short | 73% |
| 地面A.png 及反射版 | C_diamond_a | 71% |
| 地面B.png 及反射版 | C_diamond_b | 71% |
| floor1.png | D_grid_short | 70% |
| floor2.png | D_grid | 79% |

## 新贴图

1. 复制接近的预设，沿用同一 Shader。参数按原图像素填写，不随节点缩放或相机缩放换算。
2. 用 `Pattern Rect` 指定纹样的左上角和宽高。全零时使用整张贴图。有边框时把边框留在区域外。
3. 在区域内选一段光照均匀的横带，将它相对区域顶部的起止 Y 填入 `Repeat Band Px`。方砖选两条水平砖缝，菱形选一行中心和相邻行间隙。横带内的图案会镜像重复，避开标志、独特阴影和明显倒影。
4. 每增加一个 `Extra Cycles`，纹样增加两倍横带高度，再压回原区域。设为 0 可关闭加密。`Contrast` 为 1 时保留采样颜色，调低时向 `Base Color` 混合。细砖缝在远处断续时可开启 `Smooth Grid`。
5. 同时检查普通版、反射版及横纵拼接。反射若已烘焙进贴图，会随纹样一起采样。地毯和门外插画保留独立设置。
