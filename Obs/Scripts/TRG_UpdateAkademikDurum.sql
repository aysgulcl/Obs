SET QUOTED_IDENTIFIER ON;
GO
-- Öğrencinin akademik durumunu (Normal, Sınıf Tekrarı, Çapraz) otomatik güncelleyen trigger
-- Tablo: OgrenciDonemAGNOLari
-- İşlem: AFTER INSERT, UPDATE

CREATE TRIGGER TRG_UpdateAkademikDurum
ON OgrenciDonemAGNOLari
AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    
    DECLARE @StudentId NVARCHAR(450);
    
    -- Etkilenen öğrencileri bul
    DECLARE ogrenci_cursor CURSOR FOR
    SELECT DISTINCT StudentId FROM inserted;
    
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
        
        -- Son iki dönemin AGNO bilgilerini al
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

        -- Akademik durum belirleme mantığı (Madde 29)
        DECLARE @YeniDurum NVARCHAR(50) = 'Normal';
        
        IF @SonAGNO < 2.00 AND @OncekiAGNO < 2.00
        BEGIN
            -- Aynı yıl içinde mi?
            IF @SonAkademikYil = @OncekiAkademikYil
            BEGIN
                SET @YeniDurum = 'SinifTekrari';
            END
            ELSE
            BEGIN
                SET @YeniDurum = 'Capraz';
            END
        END

        -- Kullanıcı tablosunu güncelle
        UPDATE Kullanicilar
        SET AkademikDurum = @YeniDurum
        WHERE Id = @StudentId;
        
        FETCH NEXT FROM ogrenci_cursor INTO @StudentId;
    END

    CLOSE ogrenci_cursor;
    DEALLOCATE ogrenci_cursor;
END;
GO
