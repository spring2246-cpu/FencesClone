@echo off
chcp 65001 >nul
cd /d "%~dp0"

echo ============================================
echo  FencesClone 编译脚本
echo ============================================

dotnet --list-sdks >nul 2>&1
if errorlevel 1 (
    echo [错误] 未检测到 .NET SDK。
    echo 请先安装 .NET 8 SDK: https://dotnet.microsoft.com/download/dotnet/8.0
    pause
    exit /b 1
)

echo 正在发布（框架依赖版，需本机已装 .NET 8 运行时）...
dotnet publish -c Release -o out

if errorlevel 1 (
    echo.
    echo [编译失败] 请把上面的报错信息发出来。
    pause
    exit /b 1
)

echo.
echo [完成] 输出目录: %~dp0out
echo 运行: out\FencesClone.exe
pause
