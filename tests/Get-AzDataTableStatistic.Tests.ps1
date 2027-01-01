BeforeAll {
    # The switch is read once when the module loads, so each case runs in its own process.
    $Script:ModulePath = (Get-Module AzBobbyTables).Path
    function Invoke-Scenario {
        param([string]$Enabled)
        $Script = {
            param($ModulePath)
            Import-Module $ModulePath
            $Connection = 'DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey=Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==;TableEndpoint=http://127.0.0.1:10002/devstoreaccount1;'
            $TableName = 'StatsTest' + [guid]::NewGuid().ToString('N').Substring(0, 8)
            $Context = New-AzDataTableContext -ConnectionString $Connection -TableName $TableName
            New-AzDataTable -Context $Context
            $null = Get-AzDataTableStatistic -Reset
            Add-AzDataTableEntity -Context $Context -Entity @(foreach ($i in 1..3) { @{ PartitionKey = 'p'; RowKey = "$i"; Value = 'x' * 100 } }) -Force
            $Read = @(Get-AzDataTableEntity -Context $Context -Filter "PartitionKey eq 'p'")
            Remove-AzDataTableEntity -Context $Context -Entity $Read
            $Missing = New-AzDataTableContext -ConnectionString $Connection -TableName ($TableName + 'missing')
            try { $null = Get-AzDataTableEntity -Context $Missing -ErrorAction Stop } catch { }
            $Stats = @(Get-AzDataTableStatistic -Reset)
            $ConflictContext = New-AzDataTableContext -ConnectionString $Connection -TableName ($TableName + 'conflict')
            New-AzDataTable -Context $ConflictContext
            Add-AzDataTableEntity -Context $ConflictContext -Entity @{ PartitionKey = 'p'; RowKey = 'lock' }
            $null = Get-AzDataTableStatistic -Reset
            try { Add-AzDataTableEntity -Context $ConflictContext -Entity @{ PartitionKey = 'p'; RowKey = 'lock' } -ErrorAction Stop } catch { }
            $Conflict = @(Get-AzDataTableStatistic -Reset | Where-Object { $_.Table -eq ($TableName + 'conflict') })
            Remove-AzDataTable -Context $ConflictContext
            $AfterReset = @(Get-AzDataTableStatistic | Where-Object { $_.Table -eq $TableName })
            Remove-AzDataTable -Context $Context
            [pscustomobject]@{
                ReadCount  = $Read.Count
                Batch      = $Stats | Where-Object { $_.Table -eq $TableName -and $_.Method -eq 'BATCH' }
                Get        = $Stats | Where-Object { $_.Table -eq $TableName -and $_.Method -eq 'GET' }
                Delete     = $Stats | Where-Object { $_.Table -eq $TableName -and $_.Method -eq 'BATCH-DELETE' }
                Missing    = $Stats | Where-Object { $_.Table -eq ($TableName + 'missing') }
                Conflict   = $Conflict
                Total      = $Stats.Count
                AfterReset = $AfterReset.Count
            } | ConvertTo-Json -Depth 4 -Compress
        }
        $env:AZBOBBYTABLES_STATISTICS = $Enabled
        try {
            $Json = pwsh -NoProfile -NonInteractive -Command "& { $Script } '$Script:ModulePath'" 2>$null | Select-Object -Last 1
        } finally {
            Remove-Item Env:AZBOBBYTABLES_STATISTICS -ErrorAction SilentlyContinue
        }
        $Json | ConvertFrom-Json
    }
}

Describe 'Get-AzDataTableStatistic' {
    Context 'when AZBOBBYTABLES_STATISTICS is set' {
        BeforeAll { $Script:Result = Invoke-Scenario -Enabled '1' }

        It 'counts a transaction as BATCH with the bytes sent' {
            $Result.Batch.Requests | Should -Be 1
            $Result.Batch.BytesSent | Should -BeGreaterThan 300
            $Result.Batch.Errors | Should -Be 0
        }

        It 'counts a transaction that only deletes as BATCH-DELETE with no bytes sent' {
            $Result.Delete.Requests | Should -Be 1
            $Result.Delete.BytesSent | Should -Be 0
            $Result.Batch.Requests | Should -Be 1
        }

        It 'counts a query as GET with the bytes received' {
            $Result.ReadCount | Should -Be 3
            $Result.Get.Requests | Should -BeGreaterOrEqual 1
            $Result.Get.BytesReceived | Should -BeGreaterThan 300
        }

        It 'counts a failed request as an error under its status code' {
            $Result.Missing.Errors | Should -BeGreaterOrEqual 1
            $Result.Missing.ErrorCodes.'404' | Should -Be $Result.Missing.Errors
        }

        It 'counts a transaction rejected inside its 202 response as an error of that BATCH' {
            $Batch = $Result.Conflict | Where-Object { $_.Method -eq 'BATCH' }
            $Batch.Requests | Should -Be 1
            $Batch.Errors | Should -Be 1
            $Batch.ErrorCodes.'409' | Should -Be 1
        }

        It 'zeroes the counters with -Reset' {
            $Result.AfterReset | Should -Be 0
        }
    }

    Context 'when AZBOBBYTABLES_STATISTICS is not set' {
        It 'counts nothing' {
            $Result = Invoke-Scenario -Enabled ''
            $Result.ReadCount | Should -Be 3
            $Result.Total | Should -Be 0
        }
    }
}
