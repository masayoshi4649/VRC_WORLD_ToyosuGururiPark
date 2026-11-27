#requires -Version 7.0
<#
公式 SDK で豊洲ぐるり公園を検査し、Windows 用のローカルワールドを生成します。
引数 UnityPath（string 型）は Unity.exe のパス、Regenerate（switch 型）はシーンの再生成指定です。
返り値はありません。終了コードは成功時 0、失敗時 1 です。
#>
[CmdletBinding()]
param(
    [string]$UnityPath,
    [switch]$Regenerate
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$project = $PSScriptRoot
$scenePath = Join-Path $project 'Assets/Toyosu/豊洲ぐるり公園.unity'
$logs = Join-Path $project 'Logs'
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss-fff'

# ----------------------------------------

<#
環境変数、Unity Hub、ローカルの導入先から対象プロジェクトの Unity を探します。
引数はありません。返り値は string 型の実行ファイルパスです。
#>
function Find-ProjectEditor {
    $versionLine = Get-Content -LiteralPath (Join-Path $project 'ProjectSettings/ProjectVersion.txt') -First 1
    $version = ($versionLine -split ':', 2)[1].Trim()
    $locations = @(
        $env:UNITY_EDITOR_PATH
        (Join-Path $env:ProgramFiles "Unity/Hub/Editor/$version/Editor/Unity.exe")
        "D:\VRC\Tools\Unity\$version\Editor\Unity.exe"
    )
    foreach ($location in $locations) {
        if ($location -and (Test-Path -LiteralPath $location -PathType Leaf)) { return $location }
    }
    throw "Unity $version の実行ファイルを -UnityPath で指定してください。"
}

<#
Unity を起動し、指定されたエディターメソッドまたは初回インポートの完了と終了コードを確認します。
引数 Method（string 型）は省略可能な実行名、LogPath（string 型）はログファイル、Quit（switch 型）は同期処理終了指定です。
返り値はありません。失敗した場合は例外を送出します。
#>
function Invoke-ProjectEditor {
    param([string]$Method, [string]$LogPath, [switch]$Quit)
    $arguments = "-batchmode -buildTarget Win64 -projectPath `"$project`" -job-worker-count 2 -logFile `"$LogPath`""
    if ($Method) { $arguments += " -executeMethod $Method" }
    if ($Quit) { $arguments += ' -quit' }
    Write-Host "Unity を実行します。ログ $LogPath"
    $process = Start-Process -FilePath $UnityPath -ArgumentList $arguments -WorkingDirectory $project -WindowStyle Hidden -PassThru -Wait
    if ($process.ExitCode -ne 0) {
        throw "Unity が終了コード $($process.ExitCode) で停止しました。ログ $LogPath"
    }
}

# ----------------------------------------

try {
    if (-not $UnityPath) { $UnityPath = Find-ProjectEditor }
    if (-not (Test-Path -LiteralPath $UnityPath -PathType Leaf)) { throw "Unity が見つかりません。$UnityPath" }
    [IO.Directory]::CreateDirectory($logs) | Out-Null
    # 初回インポート中に公式 SDK が C# スクリプトを配置します。次の起動でその型を読み込んでからビルドします。
    $udonLocator = Join-Path $project 'Assets/UdonSharp/UdonSharpDataLocator.asset'
    if (-not (Test-Path -LiteralPath $udonLocator -PathType Leaf)) {
        Invoke-ProjectEditor -LogPath (Join-Path $logs "公式SDKの初回インポート-$stamp.log") -Quit
    }
    if ($Regenerate -or -not (Test-Path -LiteralPath $scenePath -PathType Leaf)) {
        Invoke-ProjectEditor -Method 'ToyosuWorld.Generate' -LogPath (Join-Path $logs "公園の生成-$stamp.log") -Quit
    }
    if (-not (Test-Path -LiteralPath $scenePath -PathType Leaf)) { throw "生成済みのシーンが見つかりません。$scenePath" }
    $started = [datetime]::UtcNow
    Invoke-ProjectEditor -Method 'ToyosuLocalBuild.Build' -LogPath (Join-Path $logs "ローカルビルド-$stamp.log")
    $outputFile = Get-Item -LiteralPath (Join-Path $project 'Build/豊洲ぐるり公園.vrcw')
    if ($outputFile.Length -eq 0 -or $outputFile.LastWriteTimeUtc -lt $started) {
        throw '今回の実行でローカルワールドが更新されませんでした。'
    }
    Write-Host "生成しました。$($outputFile.FullName)（$($outputFile.Length) バイト）"
    exit 0
}
catch {
    Write-Error -Message $_.Exception.Message -ErrorAction Continue
    exit 1
}
