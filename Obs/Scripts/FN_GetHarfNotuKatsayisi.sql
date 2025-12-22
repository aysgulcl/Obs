-- Harf notunu katsayıya çeviren scalar-valued function
-- Parametre: @HarfNotu (nvarchar) - Harf notu (AA, BA, BB, CB, CC, DC, DD, FF)
-- Dönen: DECIMAL(3,2) - Harf notunun katsayısı (4.0, 3.5, 3.0, vb.)

CREATE FUNCTION FN_GetHarfNotuKatsayisi
(
    @HarfNotu NVARCHAR(10)
)
RETURNS DECIMAL(3, 2)
AS
BEGIN
    DECLARE @Katsayi DECIMAL(3, 2) = 0.00;
    
    SET @Katsayi = CASE 
        WHEN UPPER(LTRIM(RTRIM(@HarfNotu))) = 'AA' THEN 4.0
        WHEN UPPER(LTRIM(RTRIM(@HarfNotu))) = 'BA' THEN 3.5
        WHEN UPPER(LTRIM(RTRIM(@HarfNotu))) = 'BB' THEN 3.0
        WHEN UPPER(LTRIM(RTRIM(@HarfNotu))) = 'CB' THEN 2.5
        WHEN UPPER(LTRIM(RTRIM(@HarfNotu))) = 'CC' THEN 2.0
        WHEN UPPER(LTRIM(RTRIM(@HarfNotu))) = 'DC' THEN 1.5
        WHEN UPPER(LTRIM(RTRIM(@HarfNotu))) = 'DD' THEN 1.0
        WHEN UPPER(LTRIM(RTRIM(@HarfNotu))) = 'FF' THEN 0.0
        ELSE 0.00
    END;
    
    RETURN @Katsayi;
END;
