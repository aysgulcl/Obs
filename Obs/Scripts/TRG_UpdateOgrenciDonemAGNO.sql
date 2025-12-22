-- Öğrenci ders kayıtları değiştiğinde dönem AGNO'sunu otomatik güncelleyen trigger
-- KÜMÜLATİF AGNO: Her dönem için o döneme kadar olan TÜM derslerin AGNO'su hesaplanır
-- Örnek: 2. dönem AGNO = 1. ve 2. dönem derslerinin birlikte AGNO'su
-- Tablo: OgrenciDersKayitlari
-- İşlem: AFTER INSERT, UPDATE, DELETE
--
CREATE TRIGGER TRG_UpdateOgrenciDonemAGNO
ON OgrenciDersKayitlari
AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    
    -- Harf notu katsayıları
    DECLARE @HarfNotuKatsayilari TABLE (
        HarfNotu NVARCHAR(10),
        Katsayi DECIMAL(3, 2)
    );
    
    INSERT INTO @HarfNotuKatsayilari VALUES
        ('AA', 4.0), ('BA', 3.5), ('BB', 3.0), ('CB', 2.5),
        ('CC', 2.0), ('DC', 1.5), ('DD', 1.0), ('FF', 0.0);
    
    -- Etkilenen öğrencileri bul
    DECLARE @EtkilenenOgrenciler TABLE (
        StudentId NVARCHAR(450)
    );
    
    -- INSERT ve UPDATE için
    INSERT INTO @EtkilenenOgrenciler
    SELECT DISTINCT StudentId
    FROM inserted
    WHERE HarfNotu IS NOT NULL AND HarfNotu != '' AND HarfNotu != '-' AND HarfNotu != 'M' AND HarfNotu != 'G';
    
    -- DELETE için
    INSERT INTO @EtkilenenOgrenciler
    SELECT DISTINCT StudentId
    FROM deleted
    WHERE NOT EXISTS (
        SELECT 1 FROM inserted i 
        WHERE i.StudentId = deleted.StudentId
    );
    
    -- Her öğrenci için tüm dönemlerin kümülatif AGNO'sunu hesapla
    DECLARE @StudentId NVARCHAR(450);
    DECLARE @DonemAGNO DECIMAL(4, 2);
    DECLARE @ToplamPuan DECIMAL(10, 2);
    DECLARE @ToplamKredi INT;
    DECLARE @DonemNumarasi INT;
    DECLARE @AkademikYil INT;
    DECLARE @Donem INT;
    
    DECLARE ogrenci_cursor CURSOR FOR
    SELECT DISTINCT StudentId
    FROM @EtkilenenOgrenciler;
    
    OPEN ogrenci_cursor;
    FETCH NEXT FROM ogrenci_cursor INTO @StudentId;
    
    WHILE @@FETCH_STATUS = 0
    BEGIN
        -- Öğrencinin tüm dönem numaralarını bul (1-8 arası)
        -- Her dönem numarası için kümülatif AGNO hesapla
        DECLARE @Donemler TABLE (
            DonemNumarasi INT,
            AkademikYil INT,
            Donem INT
        );
        
        -- Öğrencinin aldığı tüm derslerin dönem bilgilerini al
        -- SADECE AktifDonemler tablosunda mevcut olan (AkademikYil, Donem) kombinasyonlarını al
        INSERT INTO @Donemler
        SELECT DISTINCT
            -- Dönem numarası hesaplama: (Sınıf - 1) * 2 + Donem
            CASE 
                WHEN dp.Sinif LIKE '1.%' THEN 1 * 2 - 2 + dp.Donem
                WHEN dp.Sinif LIKE '2.%' THEN 2 * 2 - 2 + dp.Donem
                WHEN dp.Sinif LIKE '3.%' THEN 3 * 2 - 2 + dp.Donem
                WHEN dp.Sinif LIKE '4.%' THEN 4 * 2 - 2 + dp.Donem
                ELSE 
                    CASE 
                        WHEN ISNUMERIC(SUBSTRING(dp.Sinif, 1, 1)) = 1 
                        THEN CAST(SUBSTRING(dp.Sinif, 1, 1) AS INT) * 2 - 2 + dp.Donem
                        ELSE 1
                    END
            END AS DonemNumarasi,
            odk.AkademikYil,
            odk.Donem
        FROM OgrenciDersKayitlari odk
        INNER JOIN DersProgramlari dp ON odk.DersProgramiId = dp.Id
        INNER JOIN AktifDonemler ad ON odk.AkademikYil = ad.AkademikYil AND odk.Donem = ad.Donem
        WHERE odk.StudentId = @StudentId
            AND odk.HarfNotu IS NOT NULL
            AND odk.HarfNotu != ''
            AND odk.HarfNotu != '-'
            AND odk.HarfNotu != 'M'
            AND odk.HarfNotu != 'G';
        
        -- Her dönem numarası için (1-8) kümülatif AGNO hesapla
        DECLARE donem_cursor CURSOR FOR
        SELECT DISTINCT DonemNumarasi
        FROM @Donemler
        WHERE DonemNumarasi BETWEEN 1 AND 8
        ORDER BY DonemNumarasi;
        
        OPEN donem_cursor;
        FETCH NEXT FROM donem_cursor INTO @DonemNumarasi;
        
        WHILE @@FETCH_STATUS = 0
        BEGIN
            -- Değişkenleri NULL olarak başlat
            SET @AkademikYil = NULL;
            SET @Donem = NULL;
            
            -- Bu dönem numarasına ait en son AkademikYil ve Donem değerlerini bul
            -- Ancak sadece AktifDonemler tablosunda mevcut olanları kullan
            SELECT TOP 1
                @AkademikYil = d.AkademikYil,
                @Donem = d.Donem
            FROM @Donemler d
            INNER JOIN AktifDonemler ad ON d.AkademikYil = ad.AkademikYil AND d.Donem = ad.Donem
            WHERE d.DonemNumarasi = @DonemNumarasi
            ORDER BY d.AkademikYil DESC, d.Donem DESC;
            
            -- Eğer bu dönem numarası için AktifDonemler'de kayıt yoksa, bu dönemi atla
            IF @AkademikYil IS NOT NULL AND @Donem IS NOT NULL
            BEGIN
                -- Bu dönem numarasına kadar olan TÜM dersleri al (kümülatif)
            WITH TumDersler AS (
                SELECT 
                    odk.Id,
                    odk.DersProgramiId,
                    odk.HarfNotu,
                    odk.Kredi,
                    odk.AkademikYil,
                    odk.Donem,
                    dp.Sinif,
                    dp.Donem AS DersDonem,
                    -- Dönem numarası hesaplama
                    CASE 
                        WHEN dp.Sinif LIKE '1.%' THEN 1 * 2 - 2 + dp.Donem
                        WHEN dp.Sinif LIKE '2.%' THEN 2 * 2 - 2 + dp.Donem
                        WHEN dp.Sinif LIKE '3.%' THEN 3 * 2 - 2 + dp.Donem
                        WHEN dp.Sinif LIKE '4.%' THEN 4 * 2 - 2 + dp.Donem
                        ELSE 
                            CASE 
                                WHEN ISNUMERIC(SUBSTRING(dp.Sinif, 1, 1)) = 1 
                                THEN CAST(SUBSTRING(dp.Sinif, 1, 1) AS INT) * 2 - 2 + dp.Donem
                                ELSE 1
                            END
                    END AS DonemNumarasi,
                    dp.DersAdi
                FROM OgrenciDersKayitlari odk
                INNER JOIN DersProgramlari dp ON odk.DersProgramiId = dp.Id
                WHERE odk.StudentId = @StudentId
                    AND odk.HarfNotu IS NOT NULL
                    AND odk.HarfNotu != ''
                    AND odk.HarfNotu != '-'
                    AND odk.HarfNotu != 'M'
                    AND odk.HarfNotu != 'G'
            ),
            SonKayitlar AS (
                SELECT 
                    Id,
                    DersProgramiId,
                    HarfNotu,
                    Kredi,
                    AkademikYil,
                    Donem,
                    DersAdi,
                    ROW_NUMBER() OVER (
                        PARTITION BY DersAdi 
                        ORDER BY AkademikYil DESC, Donem DESC
                    ) AS RowNum
                FROM TumDersler
                WHERE DonemNumarasi <= @DonemNumarasi
            )
            SELECT 
                @ToplamPuan = SUM(ISNULL(hk.Katsayi, 0) * sk.Kredi),
                @ToplamKredi = SUM(sk.Kredi)
            FROM SonKayitlar sk
            LEFT JOIN @HarfNotuKatsayilari hk ON sk.HarfNotu = hk.HarfNotu
            WHERE sk.RowNum = 1;
            
            IF @ToplamKredi > 0
                SET @DonemAGNO = ROUND(@ToplamPuan / @ToplamKredi, 2);
            ELSE
                SET @DonemAGNO = 0.00;
            
            -- OgrenciDonemAGNOLari tablosunu güncelle veya ekle
            -- Bu dönem numarasına ait kayıt var mı kontrol et (StudentId + AkademikYil + Donem unique)
            IF EXISTS (
                SELECT 1 FROM OgrenciDonemAGNOLari 
                WHERE StudentId = @StudentId 
                AND AkademikYil = @AkademikYil 
                AND Donem = @Donem
            )
            BEGIN
                UPDATE OgrenciDonemAGNOLari
                SET AGNO = @DonemAGNO,
                    GuncellemeTarihi = GETDATE()
                WHERE StudentId = @StudentId 
                AND AkademikYil = @AkademikYil 
                AND Donem = @Donem;
            END
            ELSE
            BEGIN
                INSERT INTO OgrenciDonemAGNOLari (StudentId, AkademikYil, Donem, AGNO, HesaplamaTarihi)
                VALUES (@StudentId, @AkademikYil, @Donem, @DonemAGNO, GETDATE());
            END;
            END; -- IF @AkademikYil IS NOT NULL AND @Donem IS NOT NULL
            
            FETCH NEXT FROM donem_cursor INTO @DonemNumarasi;
        END;
        
        CLOSE donem_cursor;
        DEALLOCATE donem_cursor;
        
        DELETE FROM @Donemler;
        
        FETCH NEXT FROM ogrenci_cursor INTO @StudentId;
    END;
    
    CLOSE ogrenci_cursor;
    DEALLOCATE ogrenci_cursor;
END;
