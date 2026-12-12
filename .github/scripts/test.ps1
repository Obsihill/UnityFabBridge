$ErrorActionPreference = 'Stop'
if (!(Test-Path -LiteralPath $env:UNITY_EDITOR -PathType Leaf)) { throw 'Set UNITY_EDITOR to Unity.exe.' }
$manifest = Get-Content package.json -Raw | ConvertFrom-Json
$archive = (Resolve-Path "dist/$($manifest.name)-$($manifest.version).tgz").Path.Replace('\','/')
$project = Join-Path ([IO.Path]::GetTempPath()) ("FabBridge-" + [guid]::NewGuid().ToString('N'))
foreach ($folder in 'Assets','Packages','ProjectSettings') {
    New-Item -Path "$project/$folder" -ItemType Directory | Out-Null
}
@{
    dependencies = @{
        'com.unityfab.bridge' = "file:$archive"
        'com.unity.test-framework' = '1.4.2'
        'com.unity.modules.physics' = '1.0.0'
        'com.unity.modules.unitywebrequest' = '1.0.0'
    }
    testables = @('com.unityfab.bridge')
} | ConvertTo-Json -Depth 6 | Set-Content "$project/Packages/manifest.json" -Encoding utf8
Set-Content "$project/ProjectSettings/ProjectVersion.txt" 'm_EditorVersion: 6000.3.9f1'
$xml = "$project/results.xml"
$flags = '-batchmode -nographics -projectPath "'+$project+'" -logFile "'+$project+'/editor.log" -runTests -testPlatform EditMode -assemblyNames UnityFab.Bridge.Editor.Tests -testResults "'+$xml+'"'
$proc = Start-Process -FilePath $env:UNITY_EDITOR -ArgumentList $flags -WindowStyle Hidden -PassThru
$proc.WaitForExit()
if (!(Test-Path $xml)) { throw "Missing results. Inspect $project/editor.log" }
Copy-Item -LiteralPath $xml -Destination dist/EditMode.xml
$report = ([xml](Get-Content -LiteralPath $xml -Raw)).'test-run'
$report | Select-Object total, passed, failed, skipped, result
$unexpected = $report.SelectNodes('//test-case[@result!="Passed" and not(@name="RetryRejectsAClosedScene" and @result="Skipped")]')
if ($proc.ExitCode -ne 0 -or [int]$report.total -lt 18 -or [int]$report.passed -lt 17 -or [int]$report.failed -ne 0 -or
    $unexpected.Count -or $report.result -notin 'Passed','Skipped:Ignored') { throw 'EditMode suite failed.' }
