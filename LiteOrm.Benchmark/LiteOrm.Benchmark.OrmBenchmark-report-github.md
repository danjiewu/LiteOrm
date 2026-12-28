```

BenchmarkDotNet v0.15.8, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Platinum 8358P CPU 2.60GHz, 1 CPU, 4 logical and 4 physical cores
.NET SDK 11.0.100
  [Host] : .NET 11.0.0 (11.0.0, 11.0.26.53018), X64 RyuJIT x86-64-v4

Job=MediumRun  Toolchain=InProcessEmitToolchain  IterationCount=15  
LaunchCount=1  WarmupCount=10  

```
| Method                      | BatchCount | Mean           | Error        | StdDev       | Gen0        | Gen1      | Gen2      | Allocated     |
|---------------------------- |----------- |---------------:|-------------:|-------------:|------------:|----------:|----------:|--------------:|
| **EFCore_Insert_Async**         | **10**         |     **5,807.7 μs** |    **285.78 μs** |    **267.31 μs** |     **15.6250** |         **-** |         **-** |     **456.82 KB** |
| SqlSugar_Insert_Async       | 10         |     3,525.9 μs |    118.95 μs |     99.33 μs |      3.9063 |         - |         - |     102.69 KB |
| LiteOrm_Insert_Async        | 10         |     3,364.2 μs |    428.25 μs |    379.63 μs |           - |         - |         - |      79.41 KB |
| Dapper_Insert_Async         | 10         |     3,241.0 μs |     85.77 μs |     80.23 μs |           - |         - |         - |      61.38 KB |
| FreeSql_Insert_Async        | 10         |     3,379.2 μs |     91.82 μs |     76.68 μs |      3.9063 |         - |         - |     122.48 KB |
| EFCore_Update_Async         | 10         |     5,954.9 μs |    217.51 μs |    203.46 μs |     15.6250 |    7.8125 |         - |     396.03 KB |
| SqlSugar_Update_Async       | 10         |     4,497.5 μs |    235.73 μs |    196.85 μs |      7.8125 |         - |         - |     208.26 KB |
| LiteOrm_Update_Async        | 10         |     3,609.0 μs |    100.20 μs |     83.67 μs |      3.9063 |         - |         - |      95.87 KB |
| Dapper_Update_Async         | 10         |     3,747.2 μs |    164.69 μs |    154.05 μs |           - |         - |         - |      79.03 KB |
| FreeSql_Update_Async        | 10         |     3,982.5 μs |     51.39 μs |     40.12 μs |           - |         - |         - |     183.79 KB |
| EFCore_Upsert_Async         | 10         |     6,175.4 μs |    224.46 μs |    209.96 μs |     15.6250 |    7.8125 |         - |     427.98 KB |
| SqlSugar_Upsert_Async       | 10         |     5,463.4 μs |    229.93 μs |    215.07 μs |      7.8125 |         - |         - |     293.75 KB |
| LiteOrm_Upsert_Async        | 10         |     4,103.4 μs |    127.66 μs |    113.16 μs |           - |         - |         - |     122.36 KB |
| Dapper_Upsert_Async         | 10         |     3,603.5 μs |    106.84 μs |     94.71 μs |           - |         - |         - |      74.39 KB |
| FreeSql_Upsert_Async        | 10         |     4,398.6 μs |    418.90 μs |    349.80 μs |           - |         - |         - |      82.05 KB |
| EFCore_JoinQuery_Async      | 10         |     1,045.1 μs |     18.48 μs |     16.38 μs |      7.8125 |    3.9063 |         - |     238.91 KB |
| SqlSugar_JoinQuery_Async    | 10         |       773.6 μs |     18.52 μs |     17.32 μs |      6.8359 |         - |         - |     169.13 KB |
| LiteOrm_JoinQuery_Async     | 10         |       313.0 μs |      3.71 μs |      3.28 μs |      0.9766 |    0.4883 |         - |      27.31 KB |
| Dapper_JoinQuery_Async      | 10         |       497.8 μs |     21.64 μs |     19.18 μs |           - |         - |         - |      18.35 KB |
| FreeSql_JoinQuery_Async     | 10         |       613.4 μs |     18.49 μs |     17.29 μs |      0.9766 |         - |         - |      44.53 KB |
| EFCore_SearchAs_Async       | 10         |       764.8 μs |     17.03 μs |     15.93 μs |      4.8828 |    1.9531 |         - |     137.79 KB |
| SqlSugar_SearchAs_Async     | 10         |       607.3 μs |      5.94 μs |      5.56 μs |      1.9531 |         - |         - |      56.44 KB |
| LiteOrm_SearchAs_Async      | 10         |       441.8 μs |     11.67 μs |     10.34 μs |      0.9766 |         - |         - |      31.69 KB |
| Dapper_SearchAs_Async       | 10         |       495.2 μs |      6.46 μs |      6.05 μs |           - |         - |         - |       8.62 KB |
| FreeSql_SearchAs_Async      | 10         |       598.3 μs |      9.33 μs |      8.72 μs |      0.9766 |         - |         - |      33.85 KB |
| SqlSugar_SearchAsDict_Async | 10         |       625.8 μs |     16.32 μs |     15.26 μs |      1.9531 |         - |         - |      67.56 KB |
| LiteOrm_SearchAsDict_Async  | 10         |       247.5 μs |      9.33 μs |      8.72 μs |      0.7324 |    0.2441 |         - |      23.59 KB |
| Dapper_SearchAsDict_Async   | 10         |       496.7 μs |     10.46 μs |      9.78 μs |           - |         - |         - |       9.23 KB |
| FreeSql_SearchAsDict_Async  | 10         |       555.8 μs |      5.75 μs |      5.38 μs |      1.4648 |    0.4883 |         - |         43 KB |
| **EFCore_Insert_Async**         | **100**        |    **18,958.3 μs** |    **807.24 μs** |    **755.09 μs** |    **125.0000** |   **93.7500** |         **-** |    **3231.59 KB** |
| SqlSugar_Insert_Async       | 100        |     5,637.5 μs |    155.34 μs |    145.31 μs |     31.2500 |    7.8125 |         - |     880.22 KB |
| LiteOrm_Insert_Async        | 100        |     5,305.7 μs |  1,018.21 μs |    952.44 μs |           - |         - |         - |     171.38 KB |
| Dapper_Insert_Async         | 100        |     4,874.8 μs |    235.68 μs |    196.81 μs |     15.6250 |    7.8125 |         - |      548.4 KB |
| FreeSql_Insert_Async        | 100        |     5,808.2 μs |    109.75 μs |    102.66 μs |     39.0625 |    7.8125 |         - |    1145.61 KB |
| EFCore_Update_Async         | 100        |    16,355.6 μs |  1,409.33 μs |  1,318.28 μs |     93.7500 |   31.2500 |         - |    2482.07 KB |
| SqlSugar_Update_Async       | 100        |     8,086.9 μs |    274.64 μs |    256.90 μs |     46.8750 |   15.6250 |         - |    1504.49 KB |
| LiteOrm_Update_Async        | 100        |     5,615.0 μs |    141.24 μs |    132.12 μs |      7.8125 |         - |         - |     231.95 KB |
| Dapper_Update_Async         | 100        |     5,786.6 μs |     95.11 μs |     79.42 μs |     23.4375 |    7.8125 |         - |     674.12 KB |
| FreeSql_Update_Async        | 100        |     7,678.5 μs |    309.15 μs |    289.18 μs |     54.6875 |   15.6250 |         - |    1407.19 KB |
| EFCore_Upsert_Async         | 100        |    18,652.2 μs |  1,089.56 μs |  1,019.18 μs |     93.7500 |   31.2500 |         - |    2683.83 KB |
| SqlSugar_Upsert_Async       | 100        |     9,375.9 μs |    289.96 μs |    257.04 μs |     78.1250 |   15.6250 |         - |    2034.74 KB |
| LiteOrm_Upsert_Async        | 100        |     6,404.3 μs |    203.34 μs |    190.20 μs |     23.4375 |    7.8125 |         - |     721.52 KB |
| Dapper_Upsert_Async         | 100        |     5,562.4 μs |    109.60 μs |    102.52 μs |     23.4375 |    7.8125 |         - |     625.13 KB |
| FreeSql_Upsert_Async        | 100        |     6,155.1 μs |    139.22 μs |    116.26 μs |     15.6250 |         - |         - |     517.89 KB |
| EFCore_JoinQuery_Async      | 100        |     2,860.9 μs |     46.33 μs |     36.17 μs |     42.9688 |   11.7188 |         - |    1071.53 KB |
| SqlSugar_JoinQuery_Async    | 100        |     2,055.2 μs |     16.31 μs |     12.74 μs |     39.0625 |         - |         - |      998.7 KB |
| LiteOrm_JoinQuery_Async     | 100        |     1,014.2 μs |     26.07 μs |     24.38 μs |           - |         - |         - |      42.67 KB |
| Dapper_JoinQuery_Async      | 100        |     1,405.6 μs |      8.64 μs |      7.66 μs |      1.9531 |         - |         - |      77.16 KB |
| FreeSql_JoinQuery_Async     | 100        |     1,685.5 μs |     11.23 μs |      9.38 μs |      5.8594 |    1.9531 |         - |     159.01 KB |
| EFCore_SearchAs_Async       | 100        |     1,030.2 μs |     14.84 μs |     13.88 μs |      9.7656 |    3.9063 |         - |     279.71 KB |
| SqlSugar_SearchAs_Async     | 100        |       790.5 μs |      6.96 μs |      6.17 μs |      1.9531 |         - |         - |      67.87 KB |
| LiteOrm_SearchAs_Async      | 100        |       609.0 μs |      7.85 μs |      6.55 μs |      0.9766 |         - |         - |      42.95 KB |
| Dapper_SearchAs_Async       | 100        |       621.2 μs |     21.58 μs |     20.19 μs |           - |         - |         - |      23.02 KB |
| FreeSql_SearchAs_Async      | 100        |       836.1 μs |     10.09 μs |      8.95 μs |      1.9531 |    0.9766 |         - |      70.45 KB |
| SqlSugar_SearchAsDict_Async | 100        |     1,033.2 μs |     12.46 μs |     11.65 μs |     10.7422 |    1.9531 |         - |      273.4 KB |
| LiteOrm_SearchAsDict_Async  | 100        |       416.0 μs |      4.08 μs |      3.82 μs |      1.9531 |    0.9766 |         - |      57.82 KB |
| Dapper_SearchAsDict_Async   | 100        |       624.9 μs |     18.71 μs |     17.50 μs |      0.9766 |         - |         - |      27.55 KB |
| FreeSql_SearchAsDict_Async  | 100        |       764.6 μs |     11.79 μs |     10.45 μs |      2.9297 |    0.9766 |         - |      93.04 KB |
| **EFCore_Insert_Async**         | **1000**       |   **153,993.0 μs** |  **7,554.93 μs** |  **7,066.89 μs** |   **1250.0000** | **1000.0000** |         **-** |   **32021.64 KB** |
| SqlSugar_Insert_Async       | 1000       |    36,514.4 μs |  4,068.12 μs |  3,805.32 μs |    406.2500 |  375.0000 |   93.7500 |    8666.62 KB |
| LiteOrm_Insert_Async        | 1000       |    18,590.4 μs |    452.26 μs |    400.92 μs |     62.5000 |         - |         - |    1616.29 KB |
| Dapper_Insert_Async         | 1000       |    25,762.6 μs |  2,950.21 μs |  2,615.28 μs |    312.5000 |  281.2500 |  187.5000 |    5372.03 KB |
| FreeSql_Insert_Async        | 1000       |    35,836.7 μs |  2,876.89 μs |  2,402.33 μs |    468.7500 |  218.7500 |   31.2500 |   11283.48 KB |
| EFCore_Update_Async         | 1000       |   127,363.7 μs | 11,669.49 μs | 10,915.65 μs |    800.0000 |  400.0000 |         - |   23402.31 KB |
| SqlSugar_Update_Async       | 1000       |    57,557.5 μs |  3,819.64 μs |  3,572.89 μs |    600.0000 |  400.0000 |  200.0000 |   14536.15 KB |
| LiteOrm_Update_Async        | 1000       |    28,251.0 μs |    748.99 μs |    625.44 μs |     62.5000 |   31.2500 |         - |    2082.91 KB |
| Dapper_Update_Async         | 1000       |    38,600.0 μs |  5,611.01 μs |  5,248.54 μs |    312.5000 |  250.0000 |  125.0000 |    6407.45 KB |
| FreeSql_Update_Async        | 1000       |    68,290.4 μs | 14,337.63 μs | 13,411.43 μs |    500.0000 |  200.0000 |         - |   14596.98 KB |
| EFCore_Upsert_Async         | 1000       |   134,494.0 μs |  8,946.95 μs |  8,368.99 μs |   1000.0000 |  750.0000 |         - |   25945.54 KB |
| SqlSugar_Upsert_Async       | 1000       |   112,120.5 μs |  4,637.84 μs |  4,111.32 μs |   1600.0000 |  800.0000 |         - |   41561.77 KB |
| LiteOrm_Upsert_Async        | 1000       |    25,580.3 μs |    591.63 μs |    553.41 μs |     62.5000 |   31.2500 |         - |    2174.85 KB |
| Dapper_Upsert_Async         | 1000       |    34,610.9 μs |  4,619.59 μs |  4,321.17 μs |    312.5000 |  281.2500 |  156.2500 |    5915.27 KB |
| FreeSql_Upsert_Async        | 1000       |    32,302.8 μs |  2,999.39 μs |  2,805.63 μs |    187.5000 |  125.0000 |   62.5000 |    4420.56 KB |
| EFCore_JoinQuery_Async      | 1000       |    13,626.1 μs |    223.40 μs |    208.97 μs |    375.0000 |  156.2500 |         - |    9450.03 KB |
| SqlSugar_JoinQuery_Async    | 1000       |    21,703.9 μs |  4,615.52 μs |  4,317.36 μs |    375.0000 |   93.7500 |         - |    9312.02 KB |
| LiteOrm_JoinQuery_Async     | 1000       |     7,097.4 μs |    284.93 μs |    266.52 μs |      7.8125 |         - |         - |     197.99 KB |
| Dapper_JoinQuery_Async      | 1000       |     8,774.6 μs |     84.74 μs |     70.76 μs |     15.6250 |         - |         - |     667.94 KB |
| FreeSql_JoinQuery_Async     | 1000       |    10,273.2 μs |     85.66 μs |     75.93 μs |     46.8750 |   15.6250 |         - |    1305.37 KB |
| EFCore_SearchAs_Async       | 1000       |     2,798.7 μs |     29.88 μs |     27.95 μs |     70.3125 |   23.4375 |         - |    1739.98 KB |
| SqlSugar_SearchAs_Async     | 1000       |     2,226.0 μs |     10.79 μs |     10.09 μs |      3.9063 |         - |         - |     183.25 KB |
| LiteOrm_SearchAs_Async      | 1000       |     2,021.4 μs |     20.57 μs |     18.23 μs |      3.9063 |         - |         - |     158.35 KB |
| Dapper_SearchAs_Async       | 1000       |     1,966.3 μs |     16.38 μs |     14.52 μs |      3.9063 |         - |         - |     172.36 KB |
| FreeSql_SearchAs_Async      | 1000       |     3,288.3 μs |     58.03 μs |     51.44 μs |     15.6250 |    3.9063 |         - |     444.55 KB |
| SqlSugar_SearchAsDict_Async | 1000       |     5,286.6 μs |    400.65 μs |    374.77 μs |    117.1875 |   70.3125 |   39.0625 |    2286.73 KB |
| LiteOrm_SearchAsDict_Async  | 1000       |     1,901.6 μs |     14.97 μs |     14.00 μs |     15.6250 |    5.8594 |         - |     409.45 KB |
| Dapper_SearchAsDict_Async   | 1000       |     1,979.9 μs |     12.67 μs |     11.23 μs |      7.8125 |    1.9531 |         - |     216.15 KB |
| FreeSql_SearchAsDict_Async  | 1000       |     2,716.3 μs |     23.67 μs |     20.98 μs |     27.3438 |    7.8125 |         - |     671.13 KB |
| **EFCore_Insert_Async**         | **10000**      | **1,659,390.2 μs** | **47,630.63 μs** | **44,553.72 μs** |  **13000.0000** | **7000.0000** | **1000.0000** |  **313527.78 KB** |
| SqlSugar_Insert_Async       | 10000      |   327,628.5 μs | 12,817.90 μs | 11,362.74 μs |   3000.0000 | 1000.0000 |         - |   87514.46 KB |
| LiteOrm_Insert_Async        | 10000      |   160,704.8 μs |  5,072.43 μs |  4,744.75 μs |    333.3333 |         - |         - |   16067.53 KB |
| Dapper_Insert_Async         | 10000      |   225,719.7 μs | 20,798.70 μs | 18,437.51 μs |   2000.0000 | 1666.6667 |  666.6667 |   55427.18 KB |
| FreeSql_Insert_Async        | 10000      |   324,291.7 μs | 54,240.93 μs | 50,737.00 μs |   4000.0000 |  500.0000 |         - |  113503.93 KB |
| EFCore_Update_Async         | 10000      | 1,206,357.4 μs | 63,224.86 μs | 59,140.57 μs |   9000.0000 | 4000.0000 |         - |   232541.1 KB |
| SqlSugar_Update_Async       | 10000      |   536,663.0 μs | 10,939.12 μs |  9,134.66 μs |   5000.0000 | 3000.0000 | 1000.0000 |  147022.02 KB |
| LiteOrm_Update_Async        | 10000      |   251,494.2 μs |  3,454.82 μs |  3,062.61 μs |    500.0000 |         - |         - |      20775 KB |
| Dapper_Update_Async         | 10000      |   346,540.2 μs | 21,835.20 μs | 20,424.66 μs |   2000.0000 | 1500.0000 |  500.0000 |   65535.19 KB |
| FreeSql_Update_Async        | 10000      |   482,677.6 μs | 38,648.62 μs | 34,260.99 μs |   5000.0000 | 1000.0000 |         - |  145985.36 KB |
| EFCore_Upsert_Async         | 10000      | 1,335,298.4 μs | 47,715.96 μs | 42,298.96 μs |  10000.0000 | 4000.0000 |         - |  259891.01 KB |
| SqlSugar_Upsert_Async       | 10000      | 6,449,188.3 μs | 90,636.87 μs | 84,781.79 μs | 139000.0000 | 4000.0000 | 1000.0000 | 3409799.69 KB |
| LiteOrm_Upsert_Async        | 10000      |   224,002.8 μs |  5,924.28 μs |  5,541.57 μs |    666.6667 |  333.3333 |         - |   21568.31 KB |
| Dapper_Upsert_Async         | 10000      |   296,339.9 μs | 13,950.19 μs | 13,049.01 μs |   2000.0000 | 1500.0000 |  500.0000 |   60555.78 KB |
| FreeSql_Upsert_Async        | 10000      |   241,432.1 μs |  8,512.41 μs |  7,962.52 μs |   1333.3333 |  666.6667 |         - |   44141.84 KB |
| EFCore_JoinQuery_Async      | 10000      |   159,546.1 μs |  3,002.61 μs |  2,808.64 μs |   4000.0000 | 1750.0000 |  500.0000 |   94176.34 KB |
| SqlSugar_JoinQuery_Async    | 10000      |   154,719.9 μs |  5,239.94 μs |  4,901.44 μs |   3750.0000 | 1250.0000 |         - |   92597.42 KB |
| LiteOrm_JoinQuery_Async     | 10000      |    64,416.7 μs |  3,091.23 μs |  2,891.54 μs |           - |         - |         - |    1856.85 KB |
| Dapper_JoinQuery_Async      | 10000      |    86,055.7 μs |  4,753.76 μs |  4,446.67 μs |    142.8571 |         - |         - |    6745.52 KB |
| FreeSql_JoinQuery_Async     | 10000      |   108,030.3 μs |  3,896.99 μs |  3,645.24 μs |    666.6667 |  500.0000 |  166.6667 |   12941.27 KB |
| EFCore_SearchAs_Async       | 10000      |    14,416.7 μs |    235.81 μs |    209.04 μs |    656.2500 |  328.1250 |         - |    16327.6 KB |
| SqlSugar_SearchAs_Async     | 10000      |    17,878.3 μs |  2,613.37 μs |  2,444.55 μs |     31.2500 |         - |         - |    1308.35 KB |
| LiteOrm_SearchAs_Async      | 10000      |    13,248.6 μs |    205.70 μs |    192.41 μs |     46.8750 |   15.6250 |         - |    1289.37 KB |
| Dapper_SearchAs_Async       | 10000      |    20,655.8 μs |  2,515.22 μs |  2,352.74 μs |     62.5000 |   31.2500 |         - |    1634.22 KB |
| FreeSql_SearchAs_Async      | 10000      |    38,199.1 μs |  3,422.42 μs |  3,201.33 μs |    156.2500 |   62.5000 |         - |    4156.74 KB |
| SqlSugar_SearchAsDict_Async | 10000      |    53,356.0 μs |  3,843.97 μs |  3,595.65 μs |    818.1818 |  727.2727 |   90.9091 |   22555.46 KB |
| LiteOrm_SearchAsDict_Async  | 10000      |    13,407.1 μs |    302.16 μs |    282.64 μs |    156.2500 |  109.3750 |         - |    3902.72 KB |
| Dapper_SearchAsDict_Async   | 10000      |    18,530.1 μs |  2,509.98 μs |  2,347.84 μs |     78.1250 |   31.2500 |         - |    2071.82 KB |
| FreeSql_SearchAsDict_Async  | 10000      |    31,331.1 μs |  4,179.72 μs |  3,909.71 μs |    250.0000 |  125.0000 |         - |    6310.79 KB |
