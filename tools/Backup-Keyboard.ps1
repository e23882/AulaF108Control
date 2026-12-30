# 備份 AULA F108 的按鍵表、燈光設定與巨集區。只送出讀取指令（0x82~0x85），不寫入鍵盤。
[Console]::OutputEncoding=[Text.Encoding]::UTF8
$ErrorActionPreference='Stop'
if(Get-Process AulaF108.App -ErrorAction SilentlyContinue){ 'ERROR: 請先關閉燈光程式'; exit 1 }
Add-Type -TypeDefinition @'
using System;using System.IO;using System.Threading;using System.Runtime.InteropServices;
public sealed class Reader : IDisposable {
  [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr CreateFile(string n,uint a,int s,IntPtr p,int c,int f,IntPtr t);
  [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
  [DllImport("hid.dll",SetLastError=true)] static extern bool HidD_SetFeature(IntPtr h,byte[] b,int n);
  [DllImport("hid.dll",SetLastError=true)] static extern bool HidD_GetFeature(IntPtr h,byte[] b,int n);
  IntPtr h;
  public Reader(string path){ h=CreateFile(path,0xC0000000,3,IntPtr.Zero,3,0,IntPtr.Zero); if(h==new IntPtr(-1)) throw new IOException("無法開啟鍵盤 "+Marshal.GetLastWin32Error()); }
  public byte[] Read(byte cmd,byte sub,int length){
    if(cmd<0x82||cmd>0x85) throw new ArgumentException("只允許讀取指令");
    byte[] all=new byte[length]; int total=(length+511)/512;
    for(int i=0;i<total;i++){
      int n=Math.Min(512,length-i*512); byte[] q=new byte[520];
      q[0]=6;q[1]=cmd;q[2]=sub;q[4]=(byte)total;q[5]=(byte)i;q[6]=(byte)n;q[7]=(byte)(n>>8);
      Thread.Sleep(20);
      if(!HidD_SetFeature(h,q,520)) throw new IOException("送出讀取要求失敗 "+Marshal.GetLastWin32Error());
      Thread.Sleep(30);
      byte[] r=new byte[520]; r[0]=6;
      if(!HidD_GetFeature(h,r,520)) throw new IOException("讀取失敗 "+Marshal.GetLastWin32Error());
      if(r[0]!=6||r[1]!=cmd) throw new IOException("回應不符："+BitConverter.ToString(r,0,8));
      Array.Copy(r,8,all,i*512,n);
    }
    return all;
  }
  public void Dispose(){ if(h!=IntPtr.Zero&&h!=new IntPtr(-1)) CloseHandle(h); h=IntPtr.Zero; }
}
'@
$exe='C:\Program Files (x86)\AULA F108\OemDrv.exe'
$kb=$null; $stopped=$false; $code=0
try{
  $dev=@(Get-PnpDevice -PresentOnly | Where-Object {$_.InstanceId -like 'HID\VID_258A&PID_010C&MI_01&COL06\*'})
  if($dev.Count -ne 1){ throw "找到 $($dev.Count) 個符合的鍵盤介面，預期為 1 個" }
  $path='\\?\'+$dev[0].InstanceId.Replace('\','#').ToLower()+'#{4d1e55b2-f16f-11cf-88cb-001111000030}'
  $p=@(Get-Process OemDrv -ErrorAction SilentlyContinue | Where-Object {$_.Path -eq $exe})
  if($p.Count){ $p | Stop-Process -Force; $stopped=$true; Start-Sleep 1 }
  $kb=New-Object Reader $path
  $id=$kb.Read(0x82,1,6); "型號: $([BitConverter]::ToString($id))"
  if($id[5] -ne 0xBA){ throw '型號不符，停止' }
  $dir=Join-Path (Split-Path $PSScriptRoot) ("backup\"+(Get-Date -f 'yyyyMMdd-HHmmss'))
  $blocks=@(@('keys-layer0',0x83,0,512),@('keys-layer1',0x83,1,512),@('led',0x84,0,128),@('macro',0x85,0,4096))
  $data=@{}
  foreach($b in $blocks){
    $x=$kb.Read($b[1],$b[2],$b[3]); $y=$kb.Read($b[1],$b[2],$b[3])
    if([BitConverter]::ToString($x) -ne [BitConverter]::ToString($y)){ throw "$($b[0]) 兩次讀取結果不同" }
    $data[$b[0]]=$x
  }
  [void](New-Item -ItemType Directory $dir)
  [IO.File]::WriteAllBytes("$dir\model.bin",$id)
  foreach($b in $blocks){ [IO.File]::WriteAllBytes("$dir\$($b[0]).bin",$data[$b[0]]) }
  "已備份: $dir"
}catch{ $code=1; "ERROR: $_" }
finally{
  if($kb){$kb.Dispose()}
  if($stopped){ Start-Process $exe -WorkingDirectory (Split-Path $exe); Start-Sleep 2; "OemDrv 已恢復: $([bool](Get-Process OemDrv -ErrorAction SilentlyContinue))" }
}
exit $code
