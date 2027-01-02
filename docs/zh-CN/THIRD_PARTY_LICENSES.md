[English](../../THIRD_PARTY_LICENSES.md) | **简体中文**

# 第三方组件许可说明（THIRD_PARTY_LICENSES）

本软件（哀星启动器 · Mourningstar）主程序采用 [PolyForm Noncommercial License 1.0.0](../../LICENSE) 发布
（非商业用途可自由使用、修改、分发，**禁止商业用途**，商用需另行取得书面授权）。

以下内置组件来自第三方开源项目，随本软件按各自许可证条款分发。
**这些组件不受本项目「禁止商用」条款的约束**——你可以单独依据其上游许可使用它们。

| 组件 | 打包位置 | 上游项目 | 许可证 |
| --- | --- | --- | --- |
| Darktide Mod Loader 19（加载器、mods/base、切换脚本与随包补丁） | `dmf_payload/binaries/mod_loader`、`dmf_payload/mods/base/`、`dmf_payload/bundle/`、`dmf_payload/toggle_darktide_mods.bat` | [Darktide-Mod-Framework/Darktide-Mod-Loader](https://github.com/Darktide-Mod-Framework/Darktide-Mod-Loader) | MIT |
| dtkit-patch（补丁工具） | `dmf_payload/tools/dtkit-patch.exe` | [ManShanko/dtkit-patch](https://github.com/ManShanko/dtkit-patch) | MIT OR Apache-2.0（本项目按 MIT 条款再分发） |
| SortableJS（前端拖拽排序） | `static/vendor/sortablejs/Sortable.min.js` | [SortableJS/Sortable](https://github.com/SortableJS/Sortable) | MIT |

> 注：致谢中提到的 [xsSplater/Darktide_laucher_bypass](https://github.com/xsSplater/Darktide_laucher_bypass)（GPL-3.0）仅作参考致谢，**未随本软件分发**，故本软件不承担 GPL 分发义务。

## 组件版权声明

- Darktide Mod Loader：Copyright (c) Darktide Mod Loader contributors
- dtkit-patch：Copyright (c) 2022 manshanko（亦可在 Apache-2.0 条款下使用，见上游仓库 LICENSE-APACHE）
- SortableJS：Copyright (c) 2013-2020 All contributors to Sortable

## MIT License（适用于上述所有 MIT 组件）

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
