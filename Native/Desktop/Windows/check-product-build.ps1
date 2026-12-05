param(
    [string]$SourceDirectory,
    [string]$PayloadDirectory,
    [string]$PublishList
)
$ErrorActionPreference = 'Stop'
if (-not ('AvaAvaDance.Editor.ProductBuildPolicy' -as [type])) {
    Add-Type -Path (Join-Path $PSScriptRoot '../../../Assets/AvaAvaDance/Editor/ProductBuildPolicy.cs')
}
if ($SourceDirectory) { [AvaAvaDance.Editor.ProductBuildPolicy]::CheckDesktopSource($SourceDirectory) }
if ($PayloadDirectory) { [AvaAvaDance.Editor.ProductBuildPolicy]::CheckPayload($PayloadDirectory) }
if ($PublishList) { [AvaAvaDance.Editor.ProductBuildPolicy]::CheckPublishPaths([IO.File]::ReadAllLines($PublishList)) }
