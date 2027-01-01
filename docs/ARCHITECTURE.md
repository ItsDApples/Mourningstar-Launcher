# 架构说明

## 为什么是 Tauri 2 + C#

Tauri 2 原生后端是 Rust；本仓库按需求把 **Tauri 2 用作桌面壳**（窗口、WebView2、生命周期、sidecar 管理），把 **所有业务逻辑放在 C# sidecar**。Rust 只保留一个命令 `dmm_call`，不承载业务规则，因此核心可以独立用 `dotnet test` 测试，也方便未来替换壳层。

## 进程与协议

1. Tauri 在启动时由 `src-tauri/src/host.rs` 通过 `tauri-plugin-shell` 的 sidecar 能力启动 `mourningstar-host.exe`。
2. 通过参数传入 `--data-dir`（应用数据目录）与 `--resource-dir <resource_dir>`；C# 从中定位配置/备份目录与 `dmf_payload`。首次以新应用标识启动时，旧数据目录会自动复制迁移到新目录。
3. 前端调用 `window.__TAURI__.core.invoke("dmm_call", { method, params })`；Rust 放入 blocking 线程池，将请求写成一行 JSON 到 sidecar 的 stdin。
4. sidecar stdout 每行一个 `{id, ok, result|error}` 响应；Rust 串行锁保护，避免并发写乱序。stderr 仅记日志。
5. 应用退出时 Rust 侧 `Host::Drop` 杀掉 sidecar。

## C# 核心分层

`Workspace` 是 partial class，按领域拆分：

- `Workspace.cs`：路径、配置（`config.json` 原子写）、游戏目录探测（Steam `libraryfolders.vdf` + XboxGames）。
- `Workspace.Mods.cs`：清单解析/渲染/规范化、无损启停/排序、mod 扫描、元数据、预设。
- `Workspace.Backups.cs`：快照、清单 `.bak`、恢复、删除。
- `Workspace.Dmf.cs`：DMF 状态、payload 版本、安装/覆盖、备份被替换文件、dtkit-patch 调用。
- `Workspace.Game.cs`：启动/终止/模拟运行、运行锁、日志读取。
- `Workspace.Import.cs`：安全解压（防 Zip Slip）、单 mod / 整合包导入、导出、可恢复删除。导入把 `listMode`（清单：replace / merge / keep）与 `folderMode`（模组文件夹：replace / merge / keep）作为独立轴处理；仅两项都 keep 时直接无操作返回，其余写入前备份；清单 `Merge` 中重叠 Mod 及本地已安装但未启用的 Mod 都保留本地状态，包内只追加本地既未安装、也不在清单中的新 Mod。
- `Workspace.Dependencies.cs`：依赖/顺序规则与循环依赖图检测、预设差异预览。
- `Workspace.Diagnostics.cs`：crashify / 原生崩溃块解析、MOD 错误排行、诊断 ZIP 导出。
- `Workspace.Shader.cs`：着色器缓存状态检测与启动前校验/重建（失败不阻止启动）。
- `Workspace.Nexus.cs`：Nexus Mods API Key（DPAPI）、GraphQL v2 搜索/详情、v1 直链下载、安装跟踪、版本比较与自动更新；HTTP handler 可注入以便离线测试。
- `Workspace.MyMods.cs`：自管 mod 库（`my_mods/` + `my_mods.json`）：收入/更新库副本、部署回游戏（先备份、识别源码 Junction）、移出库、换整合包前自动同步。

### 数据写入安全

- 所有写操作经 `WithWriteGuard` 检查游戏是否运行；运行中直接抛错，HTTP/RPC 层返回 `ok:false`。
- 清单写入前自动生成 `backups/mod_load_order.<时间>.bak`，最多保留 20 份。
- 所有备份统一位于 `<数据目录>/backups/`（旧 `dmf_backups/` 自动迁移合并）；`Workspace.Storage.cs` 提供备份/下载缓存/着色器缓存占用统计、手动清理与按天/数量/容量上限的定期清理。
- 配置通过临时文件 + `File.Move(overwrite)` 原子替换；备注统一持久化到 `<数据目录>/mod_notes.json`。写清单前自动备份；旧版 `notes.json` 和旧清单行尾备注会在启动/设置游戏目录时迁移进备注库。
- 删除 mod 不是硬删除：移动到 `backups/removed_<时间>/<名称>` 可找回。
- 解压时任何条目解析后的绝对路径必须位于临时目录内，否则拒绝。

## 清单格式

与 Darktide Mod Framework 约定一致：

```text
ModName                    启用（只能有 Mod 名，不能附带备注/中文）
--ModName                  停用（原位保留）
--ModName    备注           停用 + 备注（仅停用行允许）
-- 独立说明                 普通注释
```

解析器使用当前/包内已知目录名做**最长前缀匹配**（后接空白或行尾），因此 `A La Mode` 不会被拆成 `A` + 注释；旧清单/导入包里的启用行备注会被提取到 `mod_notes.json`，写入时启用行只输出 Mod 名。`set_order` 使用「位置槽」算法：目标启用顺序依次落入原有 mod 行槽位，停用行原位加 `--`，不丢注释和独立说明，新名称插入到下一个已有目标之前或上一个已有目标之后。

## 前端

`web/` 为无构建原生 SPA：

- 状态保存在内存；启停与拖拽先在本地修改 `enabledOrder`，点「保存更改」才调用 `set_order` 落盘；与 `savedOrder` 比较得出脏状态。
- 拖拽使用 HTML5 Drag & Drop；支持跨栏与同栏插到行前/行后。
- 所有用户内容经 `esc()` 转义后写入 DOM，避免模组名/注释注入 HTML。
- 视觉为浅色流光玻璃界面，六套主题色可切换；Logo 使用新方舟星翼徽记。

## 已知取舍

- 7z/rar 依赖系统外部工具；zip/tar/tgz 由 .NET 内置支持。
- 整合包导入目前保留包内清单中的 mod 行与存在项，不处理所有边缘兼容规则。
- 未运行真实游戏实机的端到端验证；DMF 安装与启动链路应在真机环境再次验收。
- 依赖检查以 `info.json.dependencies` 的 required/self_after/self_before 为准；`.mod` 中 `packages` 仅作为参考依赖展示，不参与缺依赖判定。

## 发布体积与单文件后端

- C# 业务后端打包为单文件 `mourningstar-host.exe`：纯 `net8.0`、`PublishTrimmed=true`、`TrimMode=partial`、启用内置压缩，只保留中文/英文卫星资源；约 11 MB。
- 文件夹选择对话框由 Tauri Rust 侧的 `rfd::FileDialog` 提供，不把 WinForms 带入后端。
- CI 对裁剪后的 sidecar 执行 JSON-RPC 冒烟测试（ping / status / nexus_state / get_mods）。
- NSIS 使用 LZMA 压缩；CI/Release 只分发单个安装包（约 7 MB）+ 文档 + `SHA256SUMS.txt`，不再重复压缩成外层大 ZIP。
- 后端为单文件，便于后续只替换该文件做应用自身更新；目前 Nexus 自动更新按完整 Mod 包替换，尚未接入二进制差分更新器。
