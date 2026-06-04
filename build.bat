@echo off
setlocal

:: ============================================================
:: Cluster Bombs V1 — Build & Deploy Script
:: Builds both client (BepInEx) and server mod components.
::
:: 修改下面这行来适配你的游戏路径：
::   或用环境变量: set GAME_DIR=D:\Games\SPT
::   或命令行传入: build.bat "D:\Games\SPT"
:: ============================================================

:: ---- 游戏路径配置 ----
:: 优先级: 命令行参数 > 环境变量 GAME_DIR > 此处默认值
if not "%~1"=="" (
    set "GAME_DIR=%~1"
) else if "%GAME_DIR%"=="" (
    set "GAME_DIR=E:\Games\EFT40087"
)

set "PROJECT_DIR=%~dp0"

echo.
echo ========================================================
echo   集束手雷 Cluster Bombs V1 — 编译 ^& 部署
echo ========================================================
echo.
echo   游戏目录: %GAME_DIR%
echo   项目目录: %PROJECT_DIR%
echo.

:: ============================================================
:: Step 1: Build client plugin (BepInEx)
:: ============================================================
echo [1/4] 编译客户端模组 (BepInEx)...
dotnet build "%PROJECT_DIR%ClusterBombsV1.csproj" -c Release --nologo -v q -p:GameDir="%GAME_DIR%"
if %ERRORLEVEL% NEQ 0 (
    echo   [ERROR] 客户端编译失败！
    pause
    exit /b %ERRORLEVEL%
)
echo       客户端编译成功 ^(BepInEx^)

:: ============================================================
:: Step 2: Deploy client plugin
:: ============================================================
echo [2/4] 部署客户端模组...
set "SRC_CLIENT=%PROJECT_DIR%bin\Release\net472\ClusterBombsV1.dll"
set "DEST_CLIENT=%GAME_DIR%\BepInEx\plugins\ClusterBombsV1.dll"

if exist "%SRC_CLIENT%" (
    copy /Y "%SRC_CLIENT%" "%DEST_CLIENT%" >nul 2>&1
    if %ERRORLEVEL% EQU 0 (
        echo       已部署到 BepInEx\plugins\ClusterBombsV1.dll
    ) else (
        echo       [ERROR] 部署失败！请关闭游戏后重试。
        pause
        exit /b 1
    )
) else (
    echo       [ERROR] 找不到编译输出: %SRC_CLIENT%
    pause
    exit /b 1
)

:: ============================================================
:: Step 3: Build server mod (SPT Server)
:: ============================================================
echo [3/4] 编译服务端模组 (SPT Server)...
dotnet build "%PROJECT_DIR%ServerMod\ClusterBombsV1.Server.csproj" -c Release --nologo -v q -p:GameDir="%GAME_DIR%"
if %ERRORLEVEL% NEQ 0 (
    echo   [ERROR] 服务端编译失败！
    pause
    exit /b %ERRORLEVEL%
)
echo       服务端编译成功 ^(SPT Server^)

:: ============================================================
:: Step 4: Done
:: ============================================================
echo [4/4] 部署完成！
echo.
echo   ========================================================
echo   Client:  BepInEx\plugins\ClusterBombsV1.dll
echo   Server:  user\mods\com.rainsun.clusterbombs\
echo   ========================================================
echo.
echo   启动 SPT 服务器 + 游戏，按 F12 打开配置菜单。
echo.
echo   F12 配置项:
echo     💣 分裂数量     - 手雷分裂后的总数量
echo     💣 散布角度     - 子手雷散布锥角（度）
echo     💣 分裂延迟     - 空中爆裂延迟（秒）
echo     💣 保留原手雷   - 原手雷是否也爆炸
echo     💣 启用模组     - 总开关
echo.

endlocal
pause
