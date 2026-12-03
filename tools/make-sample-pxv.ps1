# 生成一个示例 .pxv 文件（纯文本像素格式），供插件演示/自测使用
# 用法：powershell -ExecutionPolicy Bypass -File tools\make-sample-pxv.ps1 [-Width 160] [-Height 120] [-OutFile path]
param(
    [int]$Width = 160,
    [int]$Height = 120,
    [string]$OutFile = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
if ([string]::IsNullOrWhiteSpace($OutFile)) {
    $OutFile = Join-Path $root "src\plugins\PxvDecoder\samples\sample.pxv"
}
$folder = Split-Path -Parent $OutFile
if ($folder -and -not (Test-Path $folder)) { New-Item -ItemType Directory -Force -Path $folder | Out-Null }

$sb = New-Object System.Text.StringBuilder
[void]$sb.AppendLine("PXV1")
[void]$sb.AppendLine("$Width $Height")

$cx = ($Width - 1) / 2.0
$cy = ($Height - 1) / 2.0
$radius = [Math]::Min($Width, $Height) * 0.32

for ($y = 0; $y -lt $Height; $y++) {
    $row = New-Object System.Text.StringBuilder
    for ($x = 0; $x -lt $Width; $x++) {
        $dx = $x - $cx
        $dy = $y - $cy
        if ([Math]::Sqrt($dx * $dx + $dy * $dy) -le $radius) {
            $r = 245; $g = 236; $b = 248
        }
        else {
            $r = [int]($x * 255 / [Math]::Max(1, $Width - 1))
            $g = [int]($y * 255 / [Math]::Max(1, $Height - 1))
            $b = [int](200 - ($x * 120 / [Math]::Max(1, $Width - 1)))
        }

        # 必须夹紧到 0..255，否则 %02X 会输出 7 位以上，解析时会报颜色值非法
        $r = [Math]::Min(255, [Math]::Max(0, $r))
        $g = [Math]::Min(255, [Math]::Max(0, $g))
        $b = [Math]::Min(255, [Math]::Max(0, $b))
        [void]$row.Append(('{0:X2}{1:X2}{2:X2} ' -f $r, $g, $b))
    }

    [void]$sb.AppendLine($row.ToString().TrimEnd())
}

[System.IO.File]::WriteAllText($OutFile, $sb.ToString(), (New-Object System.Text.UTF8Encoding($false)))
Write-Host "已生成：$OutFile（$Width x $Height）"
