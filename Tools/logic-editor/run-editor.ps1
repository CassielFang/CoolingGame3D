# 启动《迷城双探》剧情逻辑编辑器
#
# Python 查找顺序（找到第一个装了 PyQt6 的为止）：
#   1. 环境变量 COOLING_TOOLS_PY（显式指定，最高优先级）
#   2. 脚本目录下的本地 .venv（Tools/logic-editor/.venv）
#   3. 当前已激活的 conda 环境（CONDA_PREFIX）
#   4. 从 conda base 推导出的 envs\cooling-tools
#   5. 常见 Anaconda / Miniconda 安装位置的 envs\cooling-tools
#   6. PATH 上的 python
#   7. 退回 conda run -n cooling-tools
#
# 用法：
#   .\run-editor.ps1                    打开默认案件
#   .\run-editor.ps1 <案件目录>          打开指定案件
#   .\run-editor.ps1 --check            只校验数据、不开窗口

$ErrorActionPreference = 'Continue'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$entry = Join-Path $here 'ui\main.py'
$envFile = Join-Path $here 'environment.yml'
$reqFile = Join-Path $here 'requirements-runtime.txt'

if (-not (Test-Path $entry)) {
    Write-Host "[错误] 找不到入口脚本：$entry" -ForegroundColor Red
    exit 1
}

function Test-PythonHasPyQt {
    param([string]$Path)
    if ([string]::IsNullOrWhiteSpace($Path)) { return $false }
    $Path = $Path.Trim()
    if (-not (Test-Path $Path)) { return $false }
    & $Path -c "import PyQt6" 2>$null | Out-Null
    return ($LASTEXITCODE -eq 0)
}

$candidates = [System.Collections.Generic.List[string]]::new()

# 环境变量常常带尾部空格（`set VAR=path && ...` 就会），统一 trim
if ($env:COOLING_TOOLS_PY) { $candidates.Add($env:COOLING_TOOLS_PY.Trim()) }
$localVenv = Join-Path $here '.venv\Scripts\python.exe'
if (Test-Path $localVenv) { $candidates.Add($localVenv) }
if ($env:CONDA_PREFIX) { $candidates.Add((Join-Path $env:CONDA_PREFIX.Trim() 'python.exe')) }

$condaBase = $null
if (Get-Command conda -ErrorAction SilentlyContinue) {
    # conda 可能先打印提示行，取最后一行当路径
    $condaBase = (& conda info --base 2>$null | Select-Object -Last 1)
    if ($condaBase) {
        $condaBase = $condaBase.Trim()
        $candidates.Add((Join-Path $condaBase 'envs\cooling-tools\python.exe'))
    }
}

$roots = @(
    (Join-Path $env:USERPROFILE 'anaconda3'),
    (Join-Path $env:USERPROFILE 'miniconda3'),
    (Join-Path $env:LOCALAPPDATA 'anaconda3'),
    (Join-Path $env:LOCALAPPDATA 'miniconda3'),
    'C:\ProgramData\anaconda3',
    'C:\ProgramData\miniconda3'
)
foreach ($root in $roots) {
    $candidates.Add((Join-Path $root 'envs\cooling-tools\python.exe'))
}

$pathPython = Get-Command python -ErrorAction SilentlyContinue
if ($pathPython) { $candidates.Add($pathPython.Source) }

$python = $null
foreach ($candidate in $candidates) {
    if (Test-PythonHasPyQt $candidate) {
        $python = $candidate
        break
    }
}

if ($python) {
    & $python $entry @args
    exit $LASTEXITCODE
}

# 还没建环境，但 conda 在：让 conda 自己解析（环境不存在时会报错，比静默失败好）
if ($condaBase) {
    Write-Host "[提示] 没找到装了 PyQt6 的 Python，尝试 conda run -n cooling-tools …" -ForegroundColor Yellow
    & conda run --no-capture-output -n cooling-tools python $entry @args
    if ($LASTEXITCODE -eq 0) { exit 0 }
}

# 本地 .venv 已经存在但缺依赖：直接补装
$venvDir = Join-Path $here '.venv'
$venvPython = Join-Path $venvDir 'Scripts\python.exe'
if (Test-Path $venvPython) {
    Write-Host '[提示] 本地 Python 环境缺少运行依赖，正在补装…' -ForegroundColor Yellow
    & $venvPython -m pip install -r $reqFile
    if ($LASTEXITCODE -eq 0) {
        & $venvPython $entry @args
        exit $LASTEXITCODE
    }
}

# 第一次运行：自动找系统 Python 建本地环境（非程序员不用手动敲命令）
$bootPython = $null
$bootArgs = @()
if ($pathPython) {
    $bootPython = $pathPython.Source
} else {
    $pyLauncher = Get-Command py -ErrorAction SilentlyContinue
    if ($pyLauncher) {
        $bootPython = $pyLauncher.Source
        $bootArgs = @('-3')
    }
}
if ($bootPython) {
    & $bootPython @bootArgs -c "import sys; raise SystemExit(0 if sys.version_info >= (3, 9) else 1)" 2>$null | Out-Null
    if ($LASTEXITCODE -eq 0) {
        Write-Host '[提示] 首次运行，正在创建本地运行环境并安装依赖（需要联网，可能要几分钟）…' -ForegroundColor Yellow
        & $bootPython @bootArgs -m venv $venvDir
        if (Test-Path $venvPython) {
            & $venvPython -m pip install -r $reqFile
            if ($LASTEXITCODE -eq 0) {
                & $venvPython $entry @args
                exit $LASTEXITCODE
            }
        }
    }
}

Write-Host ''
Write-Host '[错误] 没找到能运行编辑器的 Python（需要 PyQt6 + pydantic）。' -ForegroundColor Red
Write-Host '如果电脑没有 Python，请先安装 Python 3.10 或更高版本（安装时勾选 Add to PATH）。' -ForegroundColor Yellow
Write-Host ''
Write-Host '任选一种：'
Write-Host "  1) 建 conda 环境：  conda env create -f `"$envFile`""
Write-Host "  2) 指定已有环境：   set COOLING_TOOLS_PY=D:\path\to\python.exe   然后重跑本脚本"
Write-Host "  3) 用 pip 装依赖：  pip install -r `"$reqFile`""
Write-Host ''
Write-Host "已尝试过的路径："
foreach ($candidate in $candidates) { Write-Host "  - $candidate" }
exit 1
