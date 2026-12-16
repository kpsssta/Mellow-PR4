@echo off
setlocal
cd /d "%~dp0"
if not exist "Run\Server\Api.dll" (
 dotnet publish Api -c Release -o Run\Server || goto error
 dotnet publish Desktop -c Release -o Run\Client || goto error
)
powershell.exe -NoProfile -Command "$ErrorActionPreference='Stop'; $env:MARKET_DB=Join-Path $PWD 'market.db'; if(!(Test-Path $env:MARKET_DB)){do{$pass=Read-Host 'Create admin password (8+ characters)' -AsSecureString}while($pass.Length -lt 8);$env:MARKET_ADMIN=[Net.NetworkCredential]::new('',$pass).Password};$server=Start-Process dotnet -ArgumentList 'Run\Server\Api.dll --urls http://127.0.0.1:5184' -WindowStyle Hidden -PassThru;Remove-Item Env:MARKET_ADMIN -ErrorAction SilentlyContinue;try{for($i=0;$i -lt 40;$i++){if($server.HasExited){throw 'API stopped. Check port 5184 and .NET 10.'};try{if((Invoke-RestMethod http://127.0.0.1:5184 -TimeoutSec 1) -eq 'Mellow'){break}}catch{};Start-Sleep -Milliseconds 250};if($server.HasExited -or $i -eq 40){throw 'API unavailable'};Start-Process -FilePath 'Run\Client\Desktop.exe' -Wait}finally{if(!$server.HasExited){$server.Kill()}}"
if errorlevel 1 goto error
exit /b
:error
pause
