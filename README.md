# 💣 集束手雷 Cluster Bombs V1

扔出手雷后自动分裂为多枚手雷，像集束炸弹一样在空中爆裂散布。
所有参数均可通过 **F12 菜单**实时调整。

---

## 功能特性

- 🎯 **集束分裂** — 扔出一枚手雷，分裂为多枚（可配置 1～99）
- 🎲 **随机散布** — 子手雷在锥形范围内随机飞散，角度可调
- ⏱️ **分裂延迟** — 可设延迟实现空中爆裂效果（0 = 立即分裂）
- 🎮 **F12 实时配置** — 所有参数在游戏内通过配置管理器调整
- 🛑 **防递归** — 子手雷不会再次分裂，避免无限循环
- 📡 **服务端注册** — 服务器日志显示模组加载信息

---

## 安装

1. 关闭游戏和 SPT 服务器
2. 运行 `build.bat` 一键编译部署
3. 启动 SPT 服务器，再启动游戏
4. 进战局，按 **F12** 打开配置菜单

---

## F12 配置项

| 参数 | 默认值 | 范围 | 说明 |
|------|--------|------|------|
| 💣 分裂数量 | 5 | 1～99 | 手雷分裂后的总数量，设为 1 则关闭分裂 |
| 💣 散布角度 | 25° | 5～90° | 子手雷随机飞散的最大角度 |
| 💣 分裂延迟 | 0.15s | 0～2s | 延迟后分裂，越大越有空中爆裂感 |
| 💣 保留原手雷 | 是 | — | 关闭则只爆子手雷，原手雷被消耗 |
| 💣 启用模组 | 是 | — | 总开关，关闭恢复原版行为 |
| 💣 调试日志 | 否 | — | 开启详细日志（控制台会刷屏） |

---

## 编译环境

- .NET SDK 6+（实际使用 10.0.202，兼容 6/7/8/9）
- SPT 4.0+ 服务端（BepInEx + Harmony）
- 游戏路径 `E:\Games\EFT40087`（不同路径需修改 `.csproj` 中的 `HintPath`）

---

## 开发

```bash
# 一键编译 + 部署（客户端 + 服务端）
build.bat

# 仅编译客户端
dotnet build ClusterBombsV1.csproj -c Release

# 仅编译服务端
cd ServerMod && dotnet build ClusterBombsV1.Server.csproj -c Release

# 清理
dotnet clean
```

---

## 项目结构

```
ClusterBombsV1/
├── ClusterBombsV1.csproj          # 客户端 BepInEx 插件 (net472)
├── Plugin.cs                      # BepInEx 入口 + F12 中文配置
├── Patches/
│   └── GrenadeClusterPatch.cs     # Harmony 补丁 — 核心分裂逻辑
├── ServerMod/
│   ├── ClusterBombsV1.Server.csproj  # 服务端模组 (net9.0)
│   ├── Mod.cs                        # AbstractModMetadata 元数据
│   └── package.json                  # 模组清单
├── build.bat                      # 一键编译部署脚本
└── README.md
```

### 部署目标

```
客户端: BepInEx\plugins\ClusterBombsV1.dll
服务端: SPT\user\mods\com.rainsun.clusterbombs\
        ├── ClusterBombsV1.Server.dll
        └── package.json
```

---

## 工作原理

```
玩家扔手雷
  → 游戏生成 Grenade 对象，调用 Awake()
  → Harmony 补丁拦截 Awake()
  → 延迟 N 秒后（SplitDelay）
  → Instantiate() 克隆 N-1 枚子手雷
  → 每枚子手雷依次调用：
       Init()          ← 完整初始化（引信参数、弹道计算器）
       SetThrowForce() ← 施加散布速度
       StartTimer()    ← 启动引信倒计时
  → 子雷标记不分裂，避免递归
  → 引信到期 → 💥💥💥
```

---

## 作者

**兔子奶糖** 🐰🍬

## 协议

MIT
