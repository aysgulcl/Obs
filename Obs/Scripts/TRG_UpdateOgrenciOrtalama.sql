-- Öğrenci ders kayıtları güncellendiğinde öğrenci ortalamasını otomatik güncelleyen trigger
-- Tablo: OgrenciDersKayitlari
-- İşlem: AFTER UPDATE

CREATE TRIGGER TRG_UpdateOgrenciOrtalama
ON OgrenciDersKayitlari
AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    
    -- Sadece HarfNotu değiştiğinde çalışsın
    IF UPDATE(HarfNotu)
    BEGIN
        DECLARE @StudentId NVARCHAR(450);
        DECLARE @AGNO DECIMAL(4, 2);
        
        -- Güncellenen kayıtların öğrenci ID'lerini al
        DECLARE ogrenci_cursor CURSOR FOR
        SELECT DISTINCT StudentId
        FROM inserted
        WHERE HarfNotu IS NOT NULL AND HarfNotu != '' AND HarfNotu != '-' AND HarfNotu != 'M' AND HarfNotu != 'G';
        
        OPEN ogrenci_cursor;
        FETCH NEXT FROM ogrenci_cursor INTO @StudentId;
        
        WHILE @@FETCH_STATUS = 0
        BEGIN
            -- AGNO hesapla (SP kullanarak)
            EXEC SP_HesaplaOgrenciAGNO @StudentId = @StudentId, @AGNO = @AGNO OUTPUT;
            
            -- Kullanicilar tablosundaki Ortalama alanını güncelle
            UPDATE Kullanicilar
            SET Ortalama = @AGNO
            WHERE Id = @StudentId;
            
            FETCH NEXT FROM ogrenci_cursor INTO @StudentId;
        END;
        
        CLOSE ogrenci_cursor;
        DEALLOCATE ogrenci_cursor;
    END;
END;
