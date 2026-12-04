; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
TF0001 | TwelveFactor | Warning | FilesAnalyzer, invalid twelvefactor.json
TF0002 | TwelveFactor | Info | FilesAnalyzer, expired suppression
TF0301 | TwelveFactor | Warning | SecretsInCodeAnalyzer, factor III
TF0302 | TwelveFactor | Warning | FilesAnalyzer, factor III
TF0304 | TwelveFactor | Warning | EnvironmentBranchingAnalyzer, factor III
TF0401 | TwelveFactor | Warning | HardcodedLocatorAnalyzer, factor IV
TF0605 | TwelveFactor | Warning | DataProtectionKeysAnalyzer, factor VI
TF0701 | TwelveFactor | Warning | ListenAddressAnalyzer, factor VII
TF0801 | TwelveFactor | Warning | PidFileAnalyzer, factor VIII
TF1101 | TwelveFactor | Warning | FileLogSinkAnalyzer and FilesAnalyzer, factor XI
