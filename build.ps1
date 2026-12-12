$msbuilds = Get-ChildItem -Path "C:\Program Files (x86)\Microsoft Visual Studio", "C:\Program Files\Microsoft Visual Studio" -Filter "MSBuild.exe" -Recurse -ErrorAction SilentlyContinue
Write-Host "Found $($msbuilds.Count) MSBuild instances:"
foreach ($m in $msbuilds) {
    Write-Host " - $($m.FullName)"
}

# Ưu tiên bản Community, Professional, hoặc Enterprise chứa đầy đủ bộ Web Workload
$targetMsbuild = $msbuilds | Where-Object { $_.FullName -like "*Community*" -or $_.FullName -like "*Professional*" -or $_.FullName -like "*Enterprise*" } | Select-Object -First 1
if (-not $targetMsbuild) {
    $targetMsbuild = $msbuilds | Select-Object -First 1
}

if ($targetMsbuild) {
    Write-Host "Using MSBuild at: $($targetMsbuild.FullName)"
    & $targetMsbuild.FullName HamaStudio.sln /t:Build /p:Configuration=Debug
} else {
    $frameworkMsBuild = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe"
    if (Test-Path $frameworkMsBuild) {
        Write-Host "Using .NET Framework MSBuild at: $frameworkMsBuild"
        $vsTools = Join-Path $PSScriptRoot "packages\MSBuild.Microsoft.VisualStudio.Web.targets.14.0.0.3\tools\VSToolsPath"
        $cscTools = Join-Path $PSScriptRoot "packages\Microsoft.CodeDom.Providers.DotNetCompilerPlatform.2.0.1\tools\RoslynLatest"
        & $frameworkMsBuild HamaStudio.csproj /t:Build /p:Configuration=Debug "/p:VSToolsPath=$vsTools" "/p:CscToolPath=$cscTools"
    } else {
        Write-Error "MSBuild.exe not found! Please open and rebuild the project in Visual Studio manually."
    }
}
