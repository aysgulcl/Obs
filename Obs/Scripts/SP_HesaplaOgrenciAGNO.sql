-- Öğrenci AGNO (Ağırlıklı Genel Not Ortalaması) hesaplayan stored procedure
-- Parametre: @StudentId (nvarchar) - Öğrenci ID
-- Dönen: Genel AGNO değeri

CREATE PROCEDURE SP_HesaplaOgrenciAGNO
    @StudentId NVARCHAR(450),
    @AGNO DECIMAL(4, 2) OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    
    DECLARE @ToplamPuan DECIMAL(10, 2) = 0;
    DECLARE @ToplamKredi INT = 0;
    
    -- Harf notu katsayıları
    DECLARE @HarfNotuKatsayilari TABLE (
        HarfNotu NVARCHAR(10),
        Katsayi DECIMAL(3, 2)
    );
    
    INSERT INTO @HarfNotuKatsayilari VALUES
        ('AA', 4.0),
        ('BA', 3.5),
        ('BB', 3.0),
        ('CB', 2.5),
        ('CC', 2.0),
        ('DC', 1.5),
        ('DD', 1.0),
        ('FF', 0.0);
    
    -- Aynı ders için tekrar alınanları filtrele (en son not geçerli)
    WITH SonKayitlar AS (
        SELECT 
            odk.Id,
            odk.DersProgramiId,
            odk.HarfNotu,
            odk.Kredi,
            odk.AkademikYil,
            odk.Donem,
            odk.KayitTarihi,
            dp.DersAdi,
            ROW_NUMBER() OVER (
                PARTITION BY dp.DersAdi 
                ORDER BY odk.AkademikYil DESC, odk.Donem DESC, odk.KayitTarihi DESC
            ) AS RowNum
        FROM OgrenciDersKayitlari odk
        INNER JOIN DersProgramlari dp ON odk.DersProgramiId = dp.Id
        WHERE odk.StudentId = @StudentId
            AND odk.HarfNotu IS NOT NULL
            AND odk.HarfNotu != ''
            AND odk.HarfNotu != '-'
            AND odk.HarfNotu != 'M'
            AND odk.HarfNotu != 'G'
    )
    SELECT 
        @ToplamPuan = SUM(ISNULL(hk.Katsayi, 0) * sk.Kredi),
        @ToplamKredi = SUM(sk.Kredi)
    FROM SonKayitlar sk
    LEFT JOIN @HarfNotuKatsayilari hk ON sk.HarfNotu = hk.HarfNotu
    WHERE sk.RowNum = 1;
    
    -- AGNO hesapla
    IF @ToplamKredi > 0
        SET @AGNO = ROUND(@ToplamPuan / @ToplamKredi, 2);
    ELSE
        SET @AGNO = 0.00;
END;
