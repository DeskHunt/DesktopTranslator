@echo off
setlocal EnableExtensions EnableDelayedExpansion
chcp 65001 >nul
pushd "%~dp0"

set "ROOT=%CD%"
set "RELEASE=%ROOT%\Release"
set "DOTNET="
set "SIGNTOOL="
set "SIGN_MODE="
set "SIGN_METHODS=0"
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
set "DOTNET_NOLOGO=1"
if not defined DT_SIGN_TIMESTAMP set "DT_SIGN_TIMESTAMP=http://timestamp.digicert.com"

if exist "%ProgramFiles%\dotnet\dotnet.exe" set "DOTNET=%ProgramFiles%\dotnet\dotnet.exe"
if not defined DOTNET for /f "delims=" %%I in ('where dotnet 2^>nul') do if not defined DOTNET set "DOTNET=%%I"
if not defined DOTNET (
    echo [ERROR] .NET SDK 10 not found. Install .NET 10 SDK: https://dotnet.microsoft.com/download
    goto :fail
)

if exist "%RELEASE%" rmdir /s /q "%RELEASE%"
mkdir "%RELEASE%" || goto :fail

echo [1/6] Restoring packages for net10.0-windows win-x64...
"%DOTNET%" restore "%ROOT%\tests\DesktopTranslator.Tests\DesktopTranslator.Tests.csproj" --nologo -v:q
if errorlevel 1 goto :fail

echo [2/6] Running tests...
"%DOTNET%" test "%ROOT%\tests\DesktopTranslator.Tests\DesktopTranslator.Tests.csproj" -c Release --no-restore --nologo -v:q
if errorlevel 1 goto :fail

echo [3/6] Publishing self-contained single-file DesktopTranslator.exe...
"%DOTNET%" publish "%ROOT%\src\DesktopTranslator\DesktopTranslator.csproj" -c Release -r win-x64 --self-contained true --no-restore --nologo -v:q -o "%RELEASE%"
if errorlevel 1 goto :fail

echo [4/6] Verifying portable output and metadata...
if not exist "%RELEASE%\DesktopTranslator.exe" (
    echo [ERROR] Release\DesktopTranslator.exe was not produced.
    goto :fail
)
set "DT_RELEASE_EXE=%RELEASE%\DesktopTranslator.exe"
set /a FILE_COUNT=0
for %%F in ("%RELEASE%\*") do set /a FILE_COUNT+=1
if not "%FILE_COUNT%"=="1" (
    echo [ERROR] Release must contain exactly one file DesktopTranslator.exe, found %FILE_COUNT%.
    goto :fail
)
call :checkmeta
if errorlevel 1 goto :fail

echo [5/6] Authenticode signing...
if defined DT_SIGN_PFX set /a SIGN_METHODS+=1
if defined DT_SIGN_THUMBPRINT set /a SIGN_METHODS+=1
if "%SIGN_METHODS%"=="2" (
    echo [ERROR] Set only one signing source: either DT_SIGN_PFX or DT_SIGN_THUMBPRINT, not both.
    goto :fail
)
if "%SIGN_METHODS%"=="0" goto :nosigning

if defined DT_SIGN_PFX (
    if not exist "%DT_SIGN_PFX%" (
        echo [ERROR] DT_SIGN_PFX file not found.
        goto :fail
    )
    set "SIGN_MODE=PFX"
) else (
    set "SIGN_MODE=THUMBPRINT"
)

if defined DT_SIGNTOOL set "SIGNTOOL=%DT_SIGNTOOL%"
if not defined SIGNTOOL for /f "delims=" %%S in ('where signtool.exe 2^>nul') do if not defined SIGNTOOL set "SIGNTOOL=%%S"
if not defined SIGNTOOL for /f "delims=" %%D in ('dir /b /ad /o-n "%ProgramFiles(x86)%\Windows Kits\10\bin" 2^>nul') do (
    if not defined SIGNTOOL if exist "%ProgramFiles(x86)%\Windows Kits\10\bin\%%D\x64\signtool.exe" set "SIGNTOOL=%ProgramFiles(x86)%\Windows Kits\10\bin\%%D\x64\signtool.exe"
)
if not defined SIGNTOOL (
    echo [ERROR] signtool.exe not found. Install Windows SDK Signing Tools or set DT_SIGNTOOL.
    goto :fail
)
echo [INFO] signtool: %SIGNTOOL%
echo [INFO] Timestamp (RFC 3161): %DT_SIGN_TIMESTAMP%

if /i "%SIGN_MODE%"=="PFX" (
    echo [INFO] Signing mode: PFX file (DT_SIGN_PFX)
    if defined DT_SIGN_PASSWORD (
        "%SIGNTOOL%" sign /fd SHA256 /tr "%DT_SIGN_TIMESTAMP%" /td SHA256 /f "%DT_SIGN_PFX%" /p "%DT_SIGN_PASSWORD%" "%DT_RELEASE_EXE%"
    ) else (
        "%SIGNTOOL%" sign /fd SHA256 /tr "%DT_SIGN_TIMESTAMP%" /td SHA256 /f "%DT_SIGN_PFX%" "%DT_RELEASE_EXE%"
    )
) else (
    echo [INFO] Signing mode: certificate store thumbprint (DT_SIGN_THUMBPRINT)
    if /i "%DT_SIGN_MACHINE_STORE%"=="1" (
        "%SIGNTOOL%" sign /fd SHA256 /tr "%DT_SIGN_TIMESTAMP%" /td SHA256 /sha1 "%DT_SIGN_THUMBPRINT%" /sm "%DT_RELEASE_EXE%"
    ) else (
        "%SIGNTOOL%" sign /fd SHA256 /tr "%DT_SIGN_TIMESTAMP%" /td SHA256 /sha1 "%DT_SIGN_THUMBPRINT%" "%DT_RELEASE_EXE%"
    )
)
if errorlevel 1 (
    echo [ERROR] signtool sign failed.
    goto :fail
)

echo [INFO] Verifying Authenticode signature (signtool verify /pa /v)...
"%SIGNTOOL%" verify /pa /v "%DT_RELEASE_EXE%"
if errorlevel 1 (
    echo [ERROR] signtool verify failed.
    goto :fail
)
powershell -NoProfile -Command "$p=$env:DT_RELEASE_EXE; $sig=Get-AuthenticodeSignature -LiteralPath $p; $e=@(); if($sig.Status -ne 'Valid'){$e+='Status='+$sig.Status}; if($sig.SignerCertificate -eq $null){$e+='missing signer certificate'}; if($sig.TimeStamperCertificate -eq $null){$e+='missing RFC3161 timestamp'}; if($e.Count -gt 0){Write-Host ('[ERROR] Signature check failed: ' + ($e -join '; ')); exit 1}; Write-Host ('[OK] Signature: Status=' + $sig.Status + '; Signer=' + $sig.SignerCertificate.Subject + '; Thumbprint=' + $sig.SignerCertificate.Thumbprint + '; Timestamp=' + $sig.TimeStamperCertificate.NotBefore.ToString('o'))"
if errorlevel 1 goto :fail
call :checkmeta
if errorlevel 1 goto :fail
echo [OK] Authenticode signature verified.
goto :aftersign

:nosigning
if /i "%DT_SIGN_REQUIRED%"=="1" (
    echo [ERROR] DT_SIGN_REQUIRED=1, but neither DT_SIGN_PFX nor DT_SIGN_THUMBPRINT is set.
    echo [ERROR] A signed EXE is required for this build. Set a signing source and rebuild.
    goto :fail
)
echo [WARN] Code signing skipped: neither DT_SIGN_PFX nor DT_SIGN_THUMBPRINT is set.
echo [WARN] The EXE is NOT Authenticode-signed. SmartScreen may show a warning.

:aftersign
echo [6/6] Result...
powershell -NoProfile -Command "$p=$env:DT_RELEASE_EXE; $f=Get-Item -LiteralPath $p; $dir=Split-Path -Parent $p; $files=@(Get-ChildItem -LiteralPath $dir -Force); if($files.Count -ne 1 -or $files[0].Name -ne 'DesktopTranslator.exe'){Write-Host ('[ERROR] Release must contain exactly one file DesktopTranslator.exe, found ' + $files.Count); exit 1}; $h=(Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash.ToLowerInvariant(); $sig=Get-AuthenticodeSignature -LiteralPath $p; Write-Host ('[OK] File: ' + $f.FullName); Write-Host ('[OK] Size: ' + $f.Length + ' bytes'); Write-Host ('[OK] SHA256: ' + $h); Write-Host ('[OK] Signature: ' + $sig.Status); if($sig.Status -eq 'NotSigned'){Write-Host '[WARN] EXE is NOT Authenticode-signed. Supply DT_SIGN_PFX or DT_SIGN_THUMBPRINT to sign.'}"
if errorlevel 1 goto :fail

popd
exit /b 0

:checkmeta
powershell -NoProfile -Command "$p=$env:DT_RELEASE_EXE; $vi=[Diagnostics.FileVersionInfo]::GetVersionInfo($p); $e=@(); if($vi.FileVersion -ne '2.2.1.0'){$e+='FileVersion='+$vi.FileVersion}; if($vi.ProductVersion -notlike '2.2.1*'){$e+='ProductVersion='+$vi.ProductVersion}; if($vi.CompanyName -ne 'DeskHunt'){$e+='CompanyName='+$vi.CompanyName}; if($vi.ProductName -ne 'DesktopTranslator'){$e+='ProductName='+$vi.ProductName}; if($vi.FileDescription -ne 'DesktopTranslator'){$e+='FileDescription='+$vi.FileDescription}; if($vi.LegalCopyright -ne 'DeskHunt'){$e+='Copyright='+$vi.LegalCopyright}; if($e.Count -gt 0){Write-Host ('[ERROR] Metadata mismatch: ' + ($e -join '; ')); exit 1}; Write-Host ('[OK] Metadata: FileVersion=' + $vi.FileVersion + '; ProductVersion=' + $vi.ProductVersion + '; Company=' + $vi.CompanyName + '; Product=' + $vi.ProductName + '; Description=' + $vi.FileDescription + '; Copyright=' + $vi.LegalCopyright)"
exit /b %errorlevel%

:fail
echo.
echo [ERROR] Build failed.
popd
exit /b 1
