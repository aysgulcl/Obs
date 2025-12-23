SET QUOTED_IDENTIFIER ON;
GO
-- Öğrencinin mezuniyet durumunu otomatik kontrol eden trigger
-- Tablo: Kullanicilar
-- İşlem: AFTER UPDATE (Ortalama veya Sinif güncellendiğinde)
-- Amaç: 4. sınıf öğrencilerinin mezuniyet koşullarını kontrol eder ve gerekirse mezun yapar

CREATE TRIGGER TRG_AutoCheckMezuniyet
ON Kullanicilar
AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    
    -- Sadece Ortalama veya Sinif güncellendiğinde çalış
    IF NOT (UPDATE(Ortalama) OR UPDATE(Sinif))
        RETURN;
    
    -- Güncellenen kayıtları kontrol et
    DECLARE @StudentId NVARCHAR(450);
    DECLARE @Ortalama DECIMAL(4, 2);
    DECLARE @Sinif NVARCHAR(50);
    DECLARE @Mezun BIT;
    DECLARE @OldSinif NVARCHAR(50);
    DECLARE @OldOrtalama DECIMAL(4, 2);
    
    -- Güncellenen her öğrenci için kontrol yap
    DECLARE student_cursor CURSOR FOR
    SELECT 
        i.Id,
        i.Ortalama,
        i.Sinif,
        i.Mezun,
        d.Sinif AS OldSinif,
        d.Ortalama AS OldOrtalama
    FROM inserted i
    INNER JOIN deleted d ON i.Id = d.Id
    WHERE i.Mezun = 0  -- Henüz mezun olmayan öğrenciler
      AND i.Sinif = '4. Sınıf'  -- 4. sınıf öğrencileri
      AND (i.Ortalama >= 2.00 OR i.Ortalama IS NULL)  -- AGNO >= 2.00 veya NULL
      AND (
          -- Ortalama değişti ve >= 2.00 oldu
          (UPDATE(Ortalama) AND (i.Ortalama >= 2.00 AND (d.Ortalama < 2.00 OR d.Ortalama IS NULL)))
          OR
          -- Sinif 4. Sınıf'a güncellendi ve Ortalama >= 2.00
          (UPDATE(Sinif) AND i.Sinif = '4. Sınıf' AND i.Ortalama >= 2.00)
      );
    
    OPEN student_cursor;
    FETCH NEXT FROM student_cursor INTO @StudentId, @Ortalama, @Sinif, @Mezun, @OldSinif, @OldOrtalama;
    
    WHILE @@FETCH_STATUS = 0
    BEGIN
        -- Mezuniyet kontrolü için stored procedure'ü çağır
        EXEC SP_CheckAndSetMezuniyet @StudentId;
        
        FETCH NEXT FROM student_cursor INTO @StudentId, @Ortalama, @Sinif, @Mezun, @OldSinif, @OldOrtalama;
    END;
    
    CLOSE student_cursor;
    DEALLOCATE student_cursor;
END;
GO
