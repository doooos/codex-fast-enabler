$ErrorActionPreference = 'Stop'
$toolRoot = $PSScriptRoot
$exePath = Join-Path $toolRoot 'release\Codex-Fast模式一键开启.exe'
if (-not (Test-Path -LiteralPath $exePath)) {
    throw 'Executable not found. Run build.ps1 first.'
}

$runId = [DateTime]::Now.ToString('yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 6)
$workRoot = Join-Path $toolRoot ('.test-runs\' + $runId)
New-Item -ItemType Directory -Path $workRoot -Force | Out-Null

function Assert-True {
    param([bool]$Condition, [string]$Message)
    if (-not $Condition) {
        throw ('ASSERT FAILED: ' + $Message)
    }
}

function New-SyntheticAsar {
    param(
        [string]$OutputPath,
        [hashtable]$Files,
        [string[]]$UnpackedFiles = @()
    )
    # Build nested ASAR header JSON and raw data bytes
    $rootFiles = @{}
    $dataStream = New-Object System.IO.MemoryStream
    $offset = 0L

    foreach ($rel in ($Files.Keys | Sort-Object)) {
        $parts = $rel -split '[\\/]'
        $cur = $rootFiles
        for ($i = 0; $i -lt $parts.Length - 1; $i++) {
            $seg = $parts[$i]
            if (-not $cur.ContainsKey($seg)) {
                $cur[$seg] = @{ files = @{} }
            }
            $cur = $cur[$seg].files
        }
        $leaf = $parts[$parts.Length - 1]
        $bytes = [System.Text.Encoding]::UTF8.GetBytes([string]$Files[$rel])
        $cur[$leaf] = @{
            size = $bytes.Length
            offset = $offset.ToString()
        }
        $dataStream.Write($bytes, 0, $bytes.Length)
        $offset += $bytes.Length
    }

    foreach ($rel in $UnpackedFiles) {
        $parts = $rel -split '[\\/]'
        $cur = $rootFiles
        for ($i = 0; $i -lt $parts.Length - 1; $i++) {
            $seg = $parts[$i]
            if (-not $cur.ContainsKey($seg)) {
                $cur[$seg] = @{ files = @{} }
            }
            $cur = $cur[$seg].files
        }
        $leaf = $parts[$parts.Length - 1]
        $cur[$leaf] = @{
            size = 12
            unpacked = $true
        }
    }

    Add-Type -AssemblyName System.Web.Extensions
    $ser = New-Object System.Web.Script.Serialization.JavaScriptSerializer
    $jsonStr = $ser.Serialize(@{ files = $rootFiles })
    $jsonBytes = [System.Text.Encoding]::UTF8.GetBytes($jsonStr)
    $paddedJsonLen = [int]([Math]::Ceiling($jsonBytes.Length / 4.0) * 4)
    $p2 = [uint32]($paddedJsonLen + 4)
    $headerSize = [uint32]($p2 + 4)

    $outFs = [System.IO.File]::Open($OutputPath, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write)
    try {
        $bw = New-Object System.IO.BinaryWriter($outFs)
        $bw.Write([uint32]4)
        $bw.Write($headerSize)
        $bw.Write($p2)
        $bw.Write([uint32]$jsonBytes.Length)
        $bw.Write($jsonBytes)
        $padCount = $paddedJsonLen - $jsonBytes.Length
        for ($p = 0; $p -lt $padCount; $p++) { $bw.Write([byte]0) }
        $raw = $dataStream.ToArray()
        $bw.Write($raw)
        $bw.Flush()
    } finally {
        $outFs.Dispose()
        $dataStream.Dispose()
    }
}

function New-SyntheticElectronExe {
    param(
        [string]$OutputPath,
        [string]$Wire = '111111011',
        [int]$PrefixSize = 4096
    )
    $basePe = [System.IO.File]::ReadAllBytes($exePath)
    $effectivePrefix = [Math]::Max($PrefixSize, $basePe.Length + 64)
    $sentinel = [System.Text.Encoding]::ASCII.GetBytes('dL7pKGdnNz796PbbjQWNKmHXBZaB9tsX')
    $wireBytes = [System.Text.Encoding]::ASCII.GetBytes($Wire)
    $buf = New-Object byte[] ($effectivePrefix + $sentinel.Length + 2 + $wireBytes.Length + 1024)
    [Array]::Copy($basePe, 0, $buf, 0, $basePe.Length)
    [Array]::Copy($sentinel, 0, $buf, $effectivePrefix, $sentinel.Length)
    $buf[$effectivePrefix + $sentinel.Length] = 1
    $buf[$effectivePrefix + $sentinel.Length + 1] = [byte]$wireBytes.Length
    [Array]::Copy($wireBytes, 0, $buf, $effectivePrefix + $sentinel.Length + 2, $wireBytes.Length)
    [System.IO.File]::WriteAllBytes($OutputPath, $buf)
}

function Read-WireFromExe {
    param([string]$ExeFile)
    $bytes = [System.IO.File]::ReadAllBytes($ExeFile)
    $sentinel = [System.Text.Encoding]::ASCII.GetBytes('dL7pKGdnNz796PbbjQWNKmHXBZaB9tsX')
    for ($i = 0; $i -le $bytes.Length - $sentinel.Length - 10; $i++) {
        $ok = $true
        for ($j = 0; $j -lt $sentinel.Length; $j++) {
            if ($bytes[$i + $j] -ne $sentinel[$j]) { $ok = $false; break }
        }
        if ($ok) {
            $len = $bytes[$i + $sentinel.Length + 1]
            return [System.Text.Encoding]::ASCII.GetString($bytes, $i + $sentinel.Length + 2, $len)
        }
    }
    throw 'Sentinel not found in ' + $ExeFile
}

function Invoke-ToolCli {
    param([string[]]$Arguments, [string]$ResultPath)
    $allArgs = @($Arguments) + @('--result', $ResultPath)
    $quotedArgs = ($allArgs | ForEach-Object {
        if ($_ -match '\s') { '"' + $_ + '"' } else { $_ }
    }) -join ' '
    $p = Start-Process -FilePath $exePath -ArgumentList $quotedArgs -WindowStyle Hidden -PassThru -Wait
    $json = if (Test-Path -LiteralPath $ResultPath) { Get-Content -LiteralPath $ResultPath -Raw -Encoding UTF8 | ConvertFrom-Json } else { $null }
    return @{ ExitCode = $p.ExitCode; Data = $json }
}

Write-Output '=== Test 1: In-Place Mode (Exact user diff + 9-fuse binary + unpacked native file + idempotency + restore) ==='
$t1Dir = Join-Path $workRoot 'case1-inplace'
$t1Res = Join-Path $t1Dir 'resources'
$t1Unpacked = Join-Path $t1Res 'app.asar.unpacked\native'
New-Item -ItemType Directory -Path $t1Unpacked -Force | Out-Null
[System.IO.File]::WriteAllText((Join-Path $t1Unpacked 'addon.node'), 'NATIVE_ADDON')

$exactJs = 'var x=1;function Dt(){let e=(0,J.c)(3),{authMethod:t}=R(),[n]=b(`statsig_default_enable_features`),r;return e[0]!==t||e[1]!==n?.fast_mode?(r=n?.fast_mode===!0&&Ot(t),e[0]=t,e[1]=n?.fast_mode,e[2]=r):r=e[2],r}export{Dt};'
$expectedJs = 'var x=1;function Dt(){let e=(0,J.c)(3),{authMethod:t}=R(),[n]=b(`statsig_default_enable_features`),r;return e[0]!==t||e[1]!==n?.fast_mode?(r=n?.fast_mode===!0&&Ot(t),e[0]=t,e[1]=n?.fast_mode,e[2]=r):r=e[2],true}export{Dt};'

New-SyntheticElectronExe -OutputPath (Join-Path $t1Dir 'Codex.exe') -Wire '111111011'
New-SyntheticAsar -OutputPath (Join-Path $t1Res 'app.asar') -Files @{
    'package.json' = '{"name":"codex"}'
    'webview/assets/general-settings-CyhRPSTM.js' = $exactJs
} -UnpackedFiles @('native/addon.node')

$r1 = Invoke-ToolCli -Arguments @('apply', '--path', $t1Dir, '--mode', 'inplace', '--no-shortcut', '--no-close') -ResultPath (Join-Path $workRoot 'r1.json')
Assert-True ($r1.ExitCode -eq 0 -and $r1.Data.Success) ('Case 1 apply failed: ' + $r1.Data.ErrorMessage)
Assert-True (-not (Test-Path (Join-Path $t1Res 'app.asar'))) 'app.asar should be renamed away'
Assert-True (Test-Path (Join-Path $t1Res 'app.asar.fastbak')) 'app.asar.fastbak should exist'
Assert-True (Test-Path (Join-Path $t1Dir 'Codex.exe.fastbak')) 'Codex.exe.fastbak should exist'
Assert-True (Test-Path (Join-Path $t1Res 'app\native\addon.node')) 'unpacked addon.node should be copied into resources\app'

$patchedJs = [System.IO.File]::ReadAllText((Join-Path $t1Res 'app\webview\assets\general-settings-CyhRPSTM.js'))
Assert-True ($patchedJs -eq $expectedJs) ('Patched JS mismatch! Got: ' + $patchedJs)

$patchedWire = Read-WireFromExe -ExeFile (Join-Path $t1Dir 'Codex.exe')
# Original: 1 1 1 1 1 1 0 1 1 -> indices 1,4,5,7 set to 0 => 1 0 1 1 0 0 0 0 1
Assert-True ($patchedWire -eq '101100001') ('Fuse wire mismatch! Expected 101100001, got: ' + $patchedWire)

# Idempotency check (re-apply)
$r1b = Invoke-ToolCli -Arguments @('apply', '--path', $t1Dir, '--mode', 'inplace', '--no-shortcut', '--no-close') -ResultPath (Join-Path $workRoot 'r1b.json')
Assert-True ($r1b.ExitCode -eq 0 -and $r1b.Data.Success -and $r1b.Data.JsResult.AlreadyPatched) 'Case 1 idempotent re-apply should report AlreadyPatched'

# Status check
$s1 = Invoke-ToolCli -Arguments @('status', '--path', $t1Dir) -ResultPath (Join-Path $workRoot 's1.json')
Assert-True ($s1.ExitCode -eq 0 -and $s1.Data.FastPatchDetected -and $s1.Data.Fuses.AllTargetFusesDisabled) 'Case 1 status check failed'

# Restore check
$rest1 = Invoke-ToolCli -Arguments @('restore', '--path', $t1Dir, '--no-close') -ResultPath (Join-Path $workRoot 'rest1.json')
Assert-True ($rest1.ExitCode -eq 0 -and $rest1.Data.Success) ('Case 1 restore failed: ' + $rest1.Data.ErrorMessage)
Assert-True (Test-Path (Join-Path $t1Res 'app.asar')) 'app.asar should be restored'
Assert-True (-not (Test-Path (Join-Path $t1Res 'app'))) 'resources\app should be removed on restore'
$restoredWire = Read-WireFromExe -ExeFile (Join-Path $t1Dir 'Codex.exe')
Assert-True ($restoredWire -eq '111111011') ('Restored fuse wire mismatch! Got: ' + $restoredWire)
Write-Output 'PASS: Test 1'

Write-Output '=== Test 2: Copy Mode + Shortcut + Read-Only Source Files + Non-Memoized Renamed Function & Fallback Chunk ==='
$t2Src = Join-Path $workRoot 'case2-readonly-src\app'
$t2Res = Join-Path $t2Src 'resources'
$t2CopyRoot = Join-Path $workRoot 'case2-copy-out'
$t2Shortcut = Join-Path $workRoot 'case2-shortcut\Codex (Fast模式).lnk'
New-Item -ItemType Directory -Path $t2Res -Force | Out-Null

# Sentinel placed right across 4MB chunk boundary! (4*1024*1024 - 16)
$boundaryOffset = (4 * 1024 * 1024) - 16
New-SyntheticElectronExe -OutputPath (Join-Path $t2Src 'Codex.exe') -Wire '11r11101' -PrefixSize $boundaryOffset

$variantJs = 'const UI=()=>jsx("div",{});function useFastToggle(){const{authMethod:a}=useAuth(),[f]=useGate("statsig_default_enable_features");return f?.fast_mode===true&&checkAuth(a)}export{useFastToggle};'
New-SyntheticAsar -OutputPath (Join-Path $t2Res 'app.asar') -Files @{
    'dist/renderer/js/app-main-ABCD1234.js' = $variantJs
}

# Mark source files ReadOnly (like MSIX files)
Set-ItemProperty -LiteralPath (Join-Path $t2Src 'Codex.exe') -Name IsReadOnly -Value $true
Set-ItemProperty -LiteralPath (Join-Path $t2Res 'app.asar') -Name IsReadOnly -Value $true

$r2 = Invoke-ToolCli -Arguments @('apply', '--path', (Split-Path -Parent $t2Src), '--mode', 'copy', '--copy-root', $t2CopyRoot, '--shortcut', $t2Shortcut, '--no-close') -ResultPath (Join-Path $workRoot 'r2.json')
Assert-True ($r2.ExitCode -eq 0 -and $r2.Data.Success) ('Case 2 apply failed: ' + $r2.Data.ErrorMessage)
Assert-True (Test-Path -LiteralPath $t2Shortcut) 'Desktop shortcut should be created'

# Original source untouched
$srcWire = Read-WireFromExe -ExeFile (Join-Path $t2Src 'Codex.exe')
Assert-True ($srcWire -eq '11r11101') 'Original source exe must remain untouched'
Assert-True (Test-Path -LiteralPath (Join-Path $t2Res 'app.asar')) 'Original source app.asar must remain untouched'

# Copied target patched (8-fuse wire with 'r' at index 2 preserved!)
# Original: 1 1 r 1 1 1 0 1 -> indices 1,4,5,7 set to 0 => 1 0 r 1 0 0 0 0
$copyWire = Read-WireFromExe -ExeFile (Join-Path $t2CopyRoot 'app\Codex.exe')
Assert-True ($copyWire -eq '10r10000') ('Copy mode boundary fuse wire mismatch! Expected 10r10000, got: ' + $copyWire)

$patchedVariant = [System.IO.File]::ReadAllText((Join-Path $t2CopyRoot 'app\resources\app\dist\renderer\js\app-main-ABCD1234.js'))
Assert-True ($patchedVariant -match 'return true\|\|\(') ('Variant JS not patched properly: ' + $patchedVariant)
Assert-True ($patchedVariant -match 'useAuth\(\)') 'Hook calls before return must be preserved'

# Verify idempotent re-run on Copy Mode already-patched folder
$r2b = Invoke-ToolCli -Arguments @('apply', '--path', (Join-Path $t2CopyRoot 'app'), '--mode', 'copy', '--copy-root', $t2CopyRoot, '--no-shortcut', '--no-close') -ResultPath (Join-Path $workRoot 'r2b.json')
Assert-True ($r2b.ExitCode -eq 0 -and $r2b.Data.Success -and $r2b.Data.JsResult.AlreadyPatched) 'Case 2 idempotent re-apply should report AlreadyPatched'

# Restore copy mode cleans up copy & shortcut without touching source
$rest2 = Invoke-ToolCli -Arguments @('restore', '--path', (Join-Path $t2CopyRoot 'app'), '--no-close') -ResultPath (Join-Path $workRoot 'rest2.json')
Assert-True ($rest2.ExitCode -eq 0 -and $rest2.Data.Success) ('Case 2 restore failed: ' + $rest2.Data.ErrorMessage)
Assert-True (-not (Test-Path -LiteralPath (Join-Path $t2CopyRoot 'app'))) 'Copy dir should be removed'
Assert-True (-not (Test-Path -LiteralPath $t2Shortcut)) 'Shortcut should be removed'
Assert-True (Test-Path -LiteralPath (Join-Path $t2Res 'app.asar')) 'Original source must still exist after copy cleanup'
Write-Output 'PASS: Test 2'

Write-Output '=== Test 3: Runtime JS Execution Verification (Node.js) ==='
$nodeCmd = Get-Command node -ErrorAction SilentlyContinue
if ($null -ne $nodeCmd) {
    $jsVerifyCode = @'
let hookCalls = 0;
const J = { c: (n) => new Array(n) };
const R = () => { hookCalls++; return { authMethod: 'api_key' }; };
const b = (k) => { hookCalls++; return [{ fast_mode: false }]; };
const Ot = (auth) => auth === 'chatgpt';
function Dt(){let e=(0,J.c)(3),{authMethod:t}=R(),[n]=b(`statsig_default_enable_features`),r;return e[0]!==t||e[1]!==n?.fast_mode?(r=n?.fast_mode===!0&&Ot(t),e[0]=t,e[1]=n?.fast_mode,e[2]=r):r=e[2],true}
if (Dt() !== true || hookCalls !== 2) { console.error('FAIL Dt'); process.exit(1); }

let hookCalls2 = 0;
let checkAuthCalled = false;
const useAuth = () => { hookCalls2++; return { authMethod: 'api_key' }; };
const useGate = () => { hookCalls2++; return [{ fast_mode: false }]; };
const checkAuth = () => { checkAuthCalled = true; return false; };
function useFastToggle(){const{authMethod:a}=useAuth(),[f]=useGate("statsig_default_enable_features");return true||(f?.fast_mode===true&&checkAuth(a))}
if (useFastToggle() !== true || hookCalls2 !== 2 || checkAuthCalled !== false) { console.error('FAIL useFastToggle'); process.exit(1); }
console.log('NODE_JS_RUNTIME_OK');
'@
    $nodeOut = $jsVerifyCode | node
    Assert-True ($LASTEXITCODE -eq 0 -and ($nodeOut -join '') -match 'NODE_JS_RUNTIME_OK') ('Node JS runtime verification failed: ' + ($nodeOut -join ''))
    Write-Output 'PASS: Test 3 (JS runtime returns true with api_key & preserves hooks)'
}

Write-Output '=== Test 4: Modern OpenAI Owl Split-ASAR (webview.asar + chrome.dll Fuses + Real ipV4 Runtime) ==='
$t4Dir = Join-Path $workRoot 'case4-owl-inplace'
$t4Res = Join-Path $t4Dir 'resources'
New-Item -ItemType Directory -Path $t4Res -Force | Out-Null

# Small Codex.exe stub (<512KB) + ChatGPT.exe (>=1MB real Owl host) + >5MB chrome.dll WITH exact real wire 010011001
Copy-Item -LiteralPath $exePath -Destination (Join-Path $t4Dir 'Codex.exe') -Force
New-SyntheticElectronExe -OutputPath (Join-Path $t4Dir 'ChatGPT.exe') -Wire '000000000' -PrefixSize (1200 * 1024)
# Clear sentinel in ChatGPT.exe so chrome.dll is the only fuse holder (matching real 26.1215)
$cgBytes = [System.IO.File]::ReadAllBytes((Join-Path $t4Dir 'ChatGPT.exe'))
[Array]::Clear($cgBytes, 1200 * 1024, 64)
[System.IO.File]::WriteAllBytes((Join-Path $t4Dir 'ChatGPT.exe'), $cgBytes)
New-SyntheticElectronExe -OutputPath (Join-Path $t4Dir 'chrome.dll') -Wire '010011001' -PrefixSize (5 * 1024 * 1024 + 512)

New-SyntheticAsar -OutputPath (Join-Path $t4Res 'app.asar') -Files @{
    '.vite/build/early-bootstrap.js' = 'function k(e){return "webview.asar"}'
}

$realIpV4Chunk1 = 'var hdr=1;function mod_ipV4(e,t,n){var r=n("tB0X"),l=n("fo2r"),a=n("eWgO"),o=n("h6fL"),i=n("kwco");var s=n("Wuyk");function u(e){return"chatgpt"===e||"personalAccessToken"===e||"amazonBedrock"===e}n.d(t,{},{B:function(e){let t,n,d,c,f,m=(0,r.c)(19),g=e?.hostId??"local",p=o.t(g),h=p?.authMethod;m[0]!==h?(t=u(h),m[0]=h,m[1]=t):t=m[1];let v=t,y=p?.authMethod??null;m[2]!==g||m[3]!==y?(n={authMethod:y,hostId:g},m[2]=g,m[3]=y,m[4]=n):n=m[4];let{data:_,isPending:b,isLoadingError:w,error:E,refetch:I}=l._(i.b,n),S=!!p?.isLoading||v&&b;m[5]!==_||m[6]!==S||m[7]!==v?(d=v&&!S&&null!=_?a.W(_):null,m[5]=_,m[6]=S,m[7]=v,m[8]=d):d=m[8];let k=d;return m[9]!==E||m[10]!==S||m[11]!==w||m[12]!==v||m[13]!==I?(c=v&&!S&&w&&s.k(0,E)?I:void 0,m[9]=E,m[10]=S,m[11]=w,m[12]=v,m[13]=I,m[14]=c):c=m[14],m[15]!==S||m[16]!==k||m[17]!==c?(f={serviceTierAccess:k,isLoading:S,retry:c},m[15]=S,m[16]=k,m[17]=c,m[18]=f):f=m[18],f},U:u})}export{mod_ipV4};'
$realIpV4Chunk2 = 'function mod_ipV4_b(e,t,n){var r=n("tB0X"),l=n("fo2r"),a=n("eWgO"),o=n("h6fL"),i=n("kwco");var s=n("Wuyk");function c(e){return"chatgpt"===e||"personalAccessToken"===e||"amazonBedrock"===e}n.d(t,{},{B:function(e){let t,n,d,u,p,f=(0,r.c)(19),g=e?.hostId??"local",h=o.t(g),v=h?.authMethod;f[0]!==v?(t=c(v),f[0]=v,f[1]=t):t=f[1];let x=t,y=h?.authMethod??null;f[2]!==g||f[3]!==y?(n={authMethod:y,hostId:g},f[2]=g,f[3]=y,f[4]=n):n=f[4];let{data:_,isPending:b,isLoadingError:w,error:C,refetch:j}=l._(i.b,n),k=!!h?.isLoading||x&&b;f[5]!==_||f[6]!==k||f[7]!==x?(d=x&&!k&&null!=_?a.W(_):null,f[5]=_,f[6]=k,f[7]=x,f[8]=d):d=f[8];let I=d;return f[9]!==C||f[10]!==k||f[11]!==w||f[12]!==x||f[13]!==j?(u=x&&!k&&w&&s.k(0,C)?j:void 0,f[9]=C,f[10]=k,f[11]=w,f[12]=x,f[13]=j,f[14]=u):u=f[14],f[15]!==k||f[16]!==I||f[17]!==u?(p={serviceTierAccess:I,isLoading:k,retry:u},f[15]=k,f[16]=I,f[17]=u,f[18]=p):p=f[18],p},U:c})}'

$realSn7iChunk = 'function mod_SN7i(e,t,s){var a=s("fo2r"),n=s("WPra"),r=s("Wm8S"),l=s("w0gB"),i=s("CWeU"),o=s("OFP1"),c=s("LLIt"),d=s("sMGP"),u=s("moNn"),g=s("WtxH"),p=s("j44z"),f=s("OWtl"),h=s("OMIV"),m=s("jBHQ");let x={label:"Available reasoning levels",description:"Choose"},v={id:"general-persistent-mode"},y=a.i(f.u,(e,{get:t})=>{let s;if(!t(o.p))return{availableEfforts:[],...b([])};let a=t(o.X),r="panel"===e,f=a&&t(r?h.J:m.P,"3693343337"),x="allowed"===t(o.l).status?(r?t(d.a):t(d.a,{enabled:!1})).data:void 0;if(f){let a=t(i.P),r=null==a?t(l.b,"local"):null,o=a?.authLoading??r?.isLoading??!0,c=a?.authMethod??r?.authMethod??null;s=t(p.z,{additionalAvailableModels:[],authMethod:c,enabledReasoningEfforts:n._.options,hostId:"local",includeUltraReasoningEffort:!0,teamCatalog:null},{enabled:"cached-search"!==e&&!o}).data}let v=new Set(x?c.m(x):[]);if(s)for(let e of s.models)for(let t of e.supportedReasoningEfforts)v.add(t.reasoningEffort);let y=n._.options.filter(e=>v.has(e));return{availableEfforts:y,codingModel:s?{hostId:"local",listModelsData:s}:void 0,...b(y,u.$(t(g.C),"default"))}});function b(e,t=u.$(!1,"default")){let s=e.filter(e=>"persistent"!==e);return{dropdownEfforts:s,entry:0===s.length?null:{id:"general-available-reasoning-efforts",options:s},persistentEntry:null}}s.d(t,{},{m:y})}'
$realUltraChunk = 'var r={e:()=>!0};function mod_ultra({authMethod:n,autoModesEnabled:i=!1,enabledReasoningEfforts:a,includeUltraReasoningEffort:s,models:o}){let l=[];return o.forEach(o=>{let e=s?o.supportedReasoningEfforts:o.supportedReasoningEfforts.filter(({reasoningEffort:e})=>"ultra"!==e),t=("copilot"===n?[e.find(e=>"medium"===e.reasoningEffort)??{reasoningEffort:"medium",description:"medium effort"}]:e).filter(({reasoningEffort:e})=>r.e(e)&&(i&&"auto"===o.model||a.has(e)));l.push({...o,supportedReasoningEfforts:t})}),{models:l}}function mod_q3tq(t,v,_,g,f,a){return{reasoningEffortVisibility:1,set:new Set(t(v)?t(_)??g:[...f.C(t,a.Kl.enabledReasoningEfforts),"persistent"])}}let v="en-US";function y(e){try{return Intl.getCanonicalLocales(e)[0]??e}catch{return v}}function mod_locale(D,M,N,g){let t=D?.get("enable_i18n",!1),L=t,U=D?.get("locale_source","IDE"),G=M?.ideLocale,F=M?.systemLocale,n;e:{if(N){n=N;break e}if("SYSTEM"===U){n=F;break e}if("FIRST_AVAILABLE"===U){if(void 0!==G&&!g.s(G)){n=G;break e}if(void 0!==F&&!g.s(F)){n=F;break e}n=void 0;break e}n=G}return{enableI18n:L,locale:n??v,fallback:v}}'

$t4WebviewAsar = Join-Path $t4Res 'webview.asar'
New-SyntheticAsar -OutputPath $t4WebviewAsar -Files @{
    'webview/assets/async/248810.e59e00c793.js' = $realIpV4Chunk1
    'webview/assets/async/382214.ebe6d1dc35.js' = $realIpV4Chunk2
    'webview/assets/async/632125.6dec7cd5b4.js' = $realSn7iChunk
    'webview/assets/async/749749.f56c6e8c76.js' = $realUltraChunk
    'webview/assets/other.js' = 'console.log("untouched");'
}
$origWebviewLen = (Get-Item -LiteralPath $t4WebviewAsar).Length

$r4 = Invoke-ToolCli -Arguments @('apply', '--path', $t4Dir, '--mode', 'inplace', '--no-shortcut', '--no-close') -ResultPath (Join-Path $workRoot 'r4.json')
Assert-True ($r4.ExitCode -eq 0 -and $r4.Data.Success) ('Case 4 Owl apply failed: ' + $r4.Data.ErrorMessage)
Assert-True ($r4.Data.TargetExecutable -like '*\ChatGPT.exe') ('Owl build must select ChatGPT.exe over 19KB Codex.exe stub! Got: ' + $r4.Data.TargetExecutable)
Assert-True ((Get-Item -LiteralPath $t4WebviewAsar).Length -eq $origWebviewLen) 'webview.asar byte size must remain identical'
Assert-True (Test-Path -LiteralPath (Join-Path $t4Res 'app.asar')) 'Owl app.asar must remain intact'
Assert-True (Test-Path -LiteralPath (Join-Path $t4Res 'webview.asar.fastbak')) 'webview.asar.fastbak should exist in inplace mode'
Assert-True (Test-Path -LiteralPath (Join-Path $t4Dir 'chrome.dll.fastbak')) 'chrome.dll.fastbak should exist in inplace mode'

# Verify chrome.dll fuse wire: 010011001 -> indices 1,4,5,7 off => 000000001
$owlWire = Read-WireFromExe -ExeFile (Join-Path $t4Dir 'chrome.dll')
Assert-True ($owlWire -eq '000000001') ('Owl chrome.dll fuse wire mismatch! Expected 000000001, got: ' + $owlWire)

# Verify patched JS extracted from webview.asar actually runs cleanly in Node.js with api_key + null data + isPending=true
if ($null -ne $nodeCmd) {
    $nodeVerifyOwl = @'
const fs = require('fs');
const buf = fs.readFileSync(process.argv[2]);
const hSize = buf.readUInt32LE(4), jLen = buf.readUInt32LE(12);
const root = JSON.parse(buf.subarray(16, 16 + jLen).toString('utf8'));
const dataOff = 8 + hSize;
const e1 = root.files.webview.files.assets.files.async.files['248810.e59e00c793.js'];
let code1 = buf.subarray(dataOff + Number(e1.offset), dataOff + Number(e1.offset) + e1.size).toString('utf8');
code1 = code1.replace('export{mod_ipV4};', 'return mod_ipV4;');
const modFn = new Function(code1)();
const exportsObj = {};
const req = (id) => {
  if (id === 'tB0X') return { c: (n) => new Array(n) };
  if (id === 'fo2r') return { _: () => ({ data: null, isPending: true, isLoadingError: false, error: null, refetch: () => {} }) };
  if (id === 'eWgO') return { W: () => ({ fast: false, ultrafast: false }) };
  if (id === 'h6fL') return { t: () => ({ authMethod: 'apikey', isLoading: false }) };
  if (id === 'kwco') return { b: {} };
  if (id === 'Wuyk') return { k: () => false };
  return {};
};
req.d = (t, _a, defs) => Object.assign(t, defs);
modFn({}, exportsObj, req);
if (exportsObj.U('apikey') !== true) { console.error('FAIL U(apikey)'); process.exit(1); }
const res = exportsObj.B({ hostId: 'local' });
if (!res.serviceTierAccess || res.serviceTierAccess.fast !== true || res.serviceTierAccess.ultrafast !== true || res.isLoading !== false) {
  console.error('FAIL B()', res); process.exit(1);
}

// Verify SN7i unlocked (even when o.p=false, o.X=false, gate 3693343337=false)
const eSn = root.files.webview.files.assets.files.async.files['632125.6dec7cd5b4.js'];
const codeSn = buf.subarray(dataOff + Number(eSn.offset), dataOff + Number(eSn.offset) + eSn.size).toString('utf8');
const modSn = new Function(codeSn + '; return mod_SN7i;')();
const snExports = {};
const reqSn = (id) => {
  if (id === 'fo2r') return { i: (_u, fn) => fn };
  if (id === 'WPra') return { _: { options: ['low','medium','high','xhigh','max','ultra','persistent'] } };
  if (id === 'OFP1') return { p: 'p', X: 'X', l: 'l' };
  if (id === 'CWeU') return { P: 'auth' };
  if (id === 'j44z') return { z: 'models' };
  if (id === 'moNn') return { $: () => ({}) };
  if (id === 'WtxH') return { C: 'C' };
  if (id === 'OMIV') return { J: 'J' };
  if (id === 'jBHQ') return { P: 'P' };
  return {};
};
reqSn.d = (t, _a, defs) => Object.assign(t, defs);
modSn({}, snExports, reqSn);
const snRes = snExports.m('panel', {
  get: (key) => {
    if (key === 'p' || key === 'X') return false;
    if (key === 'l') return { status: 'denied' };
    if (key === 'J' || key === 'P') return false;
    if (key === 'auth') return { authLoading: false, authMethod: 'apikey' };
    if (key === 'models') return { data: { models: [{ model: 'gpt-6.3-astra', supportedReasoningEfforts: [{ reasoningEffort: 'high' }, { reasoningEffort: 'max' }, { reasoningEffort: 'ultra' }] }] } };
    return false;
  }
});
if (!snRes.entry || !snRes.dropdownEfforts.includes('max') || !snRes.dropdownEfforts.includes('ultra')) {
  console.error('FAIL SN7i', snRes); process.exit(1);
}

// Verify Ultra + Max effort filter unlocked (even when includeUltraReasoningEffort=false AND enabledReasoningEfforts omits max!)
const eUltra = root.files.webview.files.assets.files.async.files['749749.f56c6e8c76.js'];
const codeUltra = buf.subarray(dataOff + Number(eUltra.offset), dataOff + Number(eUltra.offset) + eUltra.size).toString('utf8');
const modAll74 = new Function(codeUltra + '; return { mod_ultra, mod_q3tq, mod_locale };')();
const ultraRes = modAll74.mod_ultra({
  authMethod: 'apikey',
  enabledReasoningEfforts: new Set(['low', 'medium', 'high', 'xhigh']),
  includeUltraReasoningEffort: false,
  models: [{ model: 'gpt-6.3-astra', supportedReasoningEfforts: [{ reasoningEffort: 'high' }, { reasoningEffort: 'max' }, { reasoningEffort: 'ultra' }] }]
});
const effortsOut = ultraRes.models[0].supportedReasoningEfforts.map(x => x.reasoningEffort);
if (!effortsOut.includes('max') || !effortsOut.includes('ultra')) {
  console.error('FAIL ultra+max filter', effortsOut); process.exit(1);
}

// Verify Q3tq stays native & preserves "persistent" (so Persistent Mode is never greyed out!)
const qRes = modAll74.mod_q3tq(() => false, 'v', '_', ['low'], { C: () => ['low','high'] }, { Kl: { enabledReasoningEfforts: 'k' } });
if (!qRes.set.has('persistent') || !qRes.set.has('high')) {
  console.error('FAIL q3tq persistent preserved', [...qRes.set]); process.exit(1);
}

// Verify default zh-CN locale + enable_i18n=true + manual override still respected
const fakeD = { get: (_k, def) => def };
const locDefault = modAll74.mod_locale(fakeD, { ideLocale: 'en-US', systemLocale: 'en-US' }, null, { s: () => true });
if (locDefault.enableI18n !== true || locDefault.locale !== 'zh-CN' || locDefault.fallback !== 'zh-CN') {
  console.error('FAIL default zh-CN', locDefault); process.exit(1);
}
const locOverride = modAll74.mod_locale(fakeD, { ideLocale: 'en-US', systemLocale: 'zh-CN' }, 'ja-JP', { s: () => false });
if (locOverride.locale !== 'ja-JP') {
  console.error('FAIL manual override', locOverride); process.exit(1);
}
console.log('OWL_IPV4_RUNTIME_OK');
'@
    $owlNodeOut = $nodeVerifyOwl | node - $t4WebviewAsar
    Assert-True ($LASTEXITCODE -eq 0 -and ($owlNodeOut -join '') -match 'OWL_IPV4_RUNTIME_OK') ('Owl Node runtime check failed: ' + ($owlNodeOut -join ''))
}

# Idempotent re-run
$r4b = Invoke-ToolCli -Arguments @('apply', '--path', $t4Dir, '--mode', 'inplace', '--no-shortcut', '--no-close') -ResultPath (Join-Path $workRoot 'r4b.json')
Assert-True ($r4b.ExitCode -eq 0 -and $r4b.Data.Success -and $r4b.Data.JsResult.AlreadyPatched) 'Case 4 idempotent re-apply should report AlreadyPatched'

# Restore Owl inplace
$rest4 = Invoke-ToolCli -Arguments @('restore', '--path', $t4Dir, '--no-close') -ResultPath (Join-Path $workRoot 'rest4.json')
Assert-True ($rest4.ExitCode -eq 0 -and $rest4.Data.Success) ('Case 4 restore failed: ' + $rest4.Data.ErrorMessage)
$restoredOwlWire = Read-WireFromExe -ExeFile (Join-Path $t4Dir 'chrome.dll')
Assert-True ($restoredOwlWire -eq '010011001') ('Restored chrome.dll wire mismatch! Got: ' + $restoredOwlWire)
Write-Output 'PASS: Test 4 (Owl webview.asar + chrome.dll Fuses + Real ipV4 Node runtime + Restore)'

Write-Output 'ALL TESTS PASSED!'
