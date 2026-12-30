param([switch]$Check)
[Console]::OutputEncoding=[Text.Encoding]::UTF8
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -Path "$PSScriptRoot\Mapper.cs" -ReferencedAssemblies System.Windows.Forms,System.Drawing,System.Core
$exe='C:\Program Files (x86)\AULA F108\OemDrv.exe'
$csv=if($Check){Join-Path $env:TEMP "aula-check-$PID.csv"}else{"$PSScriptRoot\led-map.csv"}
$kb=$null; $stopped=$false; $code=0
try{
  $dev=@(Get-PnpDevice -PresentOnly | Where-Object {$_.InstanceId -like 'HID\VID_258A&PID_010C&MI_01&COL06\*'})
  if($dev.Count -ne 1){ throw "找到 $($dev.Count) 個符合的鍵盤介面，預期為 1 個" }
  $path='\\?\'+$dev[0].InstanceId.Replace('\','#').ToLower()+'#{4d1e55b2-f16f-11cf-88cb-001111000030}'
  $p=@(Get-Process OemDrv -ErrorAction SilentlyContinue | Where-Object {$_.Path -eq $exe})
  if($p.Count){ $p | Stop-Process -Force; $stopped=$true; Start-Sleep 1 }
  $kb=New-Object Keyboard $path
  $form=New-Object MapperForm $kb,$csv
  if($Check){$form.RunCheck()}
  [void]$form.ShowDialog()
  if($Check){
    $rows=@(Import-Csv $csv); $rows | ForEach-Object {"$($_.led),$($_.scancode),$($_.name)"}
    $got=($rows.scancode -join ' ')
    if($got -ne '1 327 71 311'){ throw "自動測試失敗：$got" }
    'CHECK PASSED'
  }
}catch{
  $code=1; "ERROR: $_"
  if(-not $Check){[void][Windows.Forms.MessageBox]::Show("$_",'AULA F108 燈號對照工具')}
}finally{
  if($kb){$kb.Dispose()}
  if($Check -and (Test-Path $csv)){Remove-Item $csv}
  if($stopped){Start-Process $exe -WorkingDirectory (Split-Path $exe)}
}
exit $code
