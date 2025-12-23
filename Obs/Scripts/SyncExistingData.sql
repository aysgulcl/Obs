SET QUOTED_IDENTIFIER ON;
GO
-- Mevcut verileri yeni alanlarla eşitleme scripti
BEGIN TRANSACTION;

-- 1. DersProgramlari tablosundaki KayitliOgrenciSayisi alanını güncelle
-- Her ders için o derse kayıtlı toplam öğrenci sayısını bul
UPDATE dp
SET dp.KayitliOgrenciSayisi = (
    SELECT COUNT(*) 
    FROM OgrenciDersKayitlari odk 
    WHERE odk.DersProgramiId = dp.Id
)
FROM DersProgramlari dp;

-- 2. Kullanicilar tablosundaki AkademikDurum alanını güncelle
-- Madde 29 mantığına göre başlangıç değerlerini ata
DECLARE @StudentId NVARCHAR(450);
DECLARE ogrenci_cursor CURSOR FOR SELECT Id FROM Kullanicilar;

OPEN ogrenci_cursor;
FETCH NEXT FROM ogrenci_cursor INTO @StudentId;

WHILE @@FETCH_STATUS = 0
BEGIN
    DECLARE @SonAGNO DECIMAL(4, 2);
    DECLARE @OncekiAGNO DECIMAL(4, 2);
    DECLARE @SonAkademikYil INT;
    DECLARE @SonDonem INT;
    DECLARE @OncekiAkademikYil INT;
    DECLARE @OncekiDonem INT;
    
    SELECT TOP 2 
        @SonAGNO = CASE WHEN RowNum = 1 THEN AGNO ELSE @SonAGNO END,
        @OncekiAGNO = CASE WHEN RowNum = 2 THEN AGNO ELSE @OncekiAGNO END,
        @SonAkademikYil = CASE WHEN RowNum = 1 THEN AkademikYil ELSE @SonAkademikYil END,
        @SonDonem = CASE WHEN RowNum = 1 THEN Donem ELSE @SonDonem END,
        @OncekiAkademikYil = CASE WHEN RowNum = 2 THEN AkademikYil ELSE @OncekiAkademikYil END,
        @OncekiDonem = CASE WHEN RowNum = 2 THEN Donem ELSE @OncekiDonem END
    FROM (
        SELECT AGNO, AkademikYil, Donem,
               ROW_NUMBER() OVER (ORDER BY AkademikYil DESC, Donem DESC) as RowNum
        FROM OgrenciDonemAGNOLari
        WHERE StudentId = @StudentId
    ) t
    WHERE RowNum <= 2;

    DECLARE @Durum NVARCHAR(50) = 'Normal';
    IF @SonAGNO < 2.00 AND @OncekiAGNO < 2.00
    BEGIN
        IF @SonAkademikYil = @OncekiAkademikYil SET @Durum = 'SinifTekrari';
        ELSE SET @Durum = 'Capraz';
    END

    UPDATE Kullanicilar SET AkademikDurum = @Durum WHERE Id = @StudentId;
    
    FETCH NEXT FROM ogrenci_cursor INTO @StudentId;
END

CLOSE ogrenci_cursor;
DEALLOCATE ogrenci_cursor;

COMMIT;
GO
