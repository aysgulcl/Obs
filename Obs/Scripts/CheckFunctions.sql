-- Function'ların veritabanında olup olmadığını kontrol eden sorgu
-- Bu sorguyu SQL Server Management Studio'da çalıştırabilirsiniz

-- Tüm user-defined function'ları listele
SELECT 
    SCHEMA_NAME(schema_id) AS SchemaName,
    name AS FunctionName,
    type_desc AS FunctionType,
    create_date AS CreateDate,
    modify_date AS ModifyDate
FROM sys.objects
WHERE type IN ('FN', 'IF', 'TF')  -- FN = Scalar Function, IF = Inline Table Function, TF = Table Function
    AND is_ms_shipped = 0  -- Sadece user-defined function'lar
ORDER BY type_desc, name;

-- Spesifik function'ları kontrol et
SELECT 
    CASE 
        WHEN EXISTS (SELECT 1 FROM sys.objects WHERE name = 'FN_GetHarfNotuKatsayisi' AND type = 'FN') THEN 'VAR'
        ELSE 'YOK'
    END AS FN_GetHarfNotuKatsayisi,
    CASE 
        WHEN EXISTS (SELECT 1 FROM sys.objects WHERE name = 'FN_GetOgrenciToplamKredi' AND type = 'FN') THEN 'VAR'
        ELSE 'YOK'
    END AS FN_GetOgrenciToplamKredi,
    CASE 
        WHEN EXISTS (SELECT 1 FROM sys.objects WHERE name = 'FN_GetDersOgrenciListesi' AND type IN ('IF', 'TF')) THEN 'VAR'
        ELSE 'YOK'
    END AS FN_GetDersOgrenciListesi;
