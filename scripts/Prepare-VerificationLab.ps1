# Windows x64, python.org CPython 3.10 x64. All input tools are supplied locally.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Root)
$ErrorActionPreference = 'Stop'
if (Test-Path -LiteralPath $Root) { throw 'Choose a new private evidence directory.' }
$tools = @{
    'y06.exe' = $env:MTD_STAGE3D_OLD
    'y12.exe' = $env:MTD_STAGE3D_NEW
    'ffmpeg.exe' = $env:MTD_STAGE3A_FFMPEG
    'ffprobe.exe' = $env:MTD_STAGE3A_FFPROBE
    'deno.exe' = $env:MTD_STAGE3A_DENO
}
$approved = @{
    'y06.exe' = 'AC8ABEF21E2C2A6A341CFF7969B05497AAD40390B22BEB5AB1BD1CDCF8792DF5'
    'y12.exe' = '4ECF269CF8D492DF9A1E5C8B52658A2B531BB18CB7739045229707FA3D8C76B6'
}
foreach ($key in $tools.Keys) {
    $digest = (Get-FileHash -LiteralPath $tools[$key]).Hash
    if ($approved[$key] -and $digest -ne $approved[$key]) { throw "Unreviewed $key" }
}
$pyhome = py -3.10 -I -B -c 'import sys;print(sys.prefix)'
if ($LASTEXITCODE) { throw 'Python 3.10 required.' }
$Root = (New-Item -ItemType Directory -Path $Root).FullName
$lab = Join-Path $Root 'local-lab'
py -3.10 -I -B "$PSScriptRoot/WindowsOfflineLab.py" create $Root
if ($LASTEXITCODE) { throw 'Cannot prepare AppContainer.' }
foreach ($key in $tools.Keys) {
    Copy-Item -LiteralPath $tools[$key] -Destination "$lab/$key"
    if ((Get-FileHash -LiteralPath "$lab/$key").Hash -ne (Get-FileHash -LiteralPath $tools[$key]).Hash) {
        throw "Copy failed for $key"
    }
}
Copy-Item -LiteralPath "$PSScriptRoot/Qualify-VerificationRoutes.py","$PSScriptRoot/WindowsOfflineLab.py","$PSScriptRoot/Qualify-ExpertPages.py" -Destination $lab
$pydir = (New-Item "$lab/py310" -ItemType Directory).FullName
foreach ($file in 'python.exe','python310.dll','vcruntime140.dll','vcruntime140_1.dll') {
    Copy-Item -LiteralPath "$pyhome/$file" -Destination $pydir
}
Get-ChildItem "$pyhome/DLLs" -File | Where-Object {
    $_.Name -in '_socket.pyd','select.pyd','_ctypes.pyd','libffi-7.dll','_ssl.pyd','libssl-1_1.dll',
        'libcrypto-1_1.dll','_hashlib.pyd','unicodedata.pyd','_bz2.pyd','_lzma.pyd','pyexpat.pyd','_queue.pyd','_decimal.pyd'
} | Copy-Item -Destination $pydir
@'
import pathlib,zipfile,sys
lib=pathlib.Path(sys.prefix)/'Lib'
with zipfile.ZipFile(sys.argv[1],'w',compression=zipfile.ZIP_DEFLATED) as z:
    for folder in ('','http','email','email/mime','collections','encodings','importlib','urllib','re','json','ctypes','concurrent','concurrent/futures','logging','xml','xml/parsers','html','asyncio','unittest','importlib/metadata','importlib/resources','multiprocessing'):
        for file in (lib/folder).glob('*.py'):
            z.write(file,file.relative_to(lib).as_posix())
'@|py -3.10 -I -B - "$pydir/python310.zip"
if ($LASTEXITCODE) { throw 'Cannot stage the Python standard library.' }
@('python310.zip', '.', '..') | Set-Content -Encoding ascii "$pydir/python310._pth"
py -3.10 -I -B "$PSScriptRoot/Qualify-VerificationRoutes.py" create "$lab/scratch/media"
if ($LASTEXITCODE) { throw 'Cannot generate the local video.' }
Get-ChildItem $lab -File -Recurse | Get-FileHash | Export-Csv "$Root/manifest.csv"
