<#
.SYNOPSIS
公式SDKが起動した先発と同じ試験室・同じローカルワールドを開く後発端末を一つ起動します。
.PARAMETER Bundle
SDKがこの試験のために記録したワールドファイルの絶対パス（string型）です。
.PARAMETER Earlier
ビルド前に既に起動していたVRChatのプロセス番号をコンマで列挙した文字列（string型）です。
.PARAMETER CheckOnly
照合だけを行う場合に指定します（switch型）。
.OUTPUTS
返り値はありません。成功時に終了コード0、照合または起動に失敗した場合は1を返します。
#>
param(
    [Parameter(Mandatory)][string]$Bundle,
    [AllowEmptyString()][string]$Earlier = '',
    [switch]$CheckOnly
)
$ErrorActionPreference='Stop'
try {
    $expected=(Get-Item -LiteralPath $Bundle).FullName
    $ignored=@($Earlier.Split(',') | Where-Object { $_ } | ForEach-Object {[int]$_})
    $candidates=@()
    foreach($item in (Get-CimInstance Win32_Process -Filter "Name='VRChat.exe'")) {
        if($ignored -contains [int]$item.ProcessId -or !$item.ExecutablePath) {continue}
        if($item.CommandLine -notmatch '--enable-sdk-log-levels' -or $item.CommandLine -notmatch '--no-vr') {continue}
        $match=[regex]::Match($item.CommandLine,'(?:^|\s)--url="?(?<room>create\?roomId=\d+&hidden=true&name=[^&\s"]+&url=(?<disk>file[^\s"&]+))"?(?:\s|$)',[Text.RegularExpressions.RegexOptions]::IgnoreCase)
        if(!$match.Success) {continue}
        $disk=[Uri][Uri]::UnescapeDataString($match.Groups['disk'].Value)
        if(!$disk.IsFile -or ![StringComparer]::OrdinalIgnoreCase.Equals([IO.Path]::GetFullPath($disk.LocalPath),$expected)) {continue}
        $candidates+=@([pscustomobject]@{Exe=$item.ExecutablePath;Room=$match.Groups['room'].Value})
    }
    if($candidates.Count -ne 1) {throw '今回のローカルファイルを開いた先発端末を一つに特定できません。'}
    if(!$CheckOnly) {
        $first=$candidates[0]
        $arguments=@(('--url='+$first.Room),'--enable-debug-gui','--enable-sdk-log-levels','--enable-udon-debug-logging','--no-vr')
        $joined=Start-Process -FilePath $first.Exe -ArgumentList $arguments -WindowStyle Hidden -PassThru
        if(!$joined) {throw '後発の公式VRChatを起動できません。'}
    }
    exit 0
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}