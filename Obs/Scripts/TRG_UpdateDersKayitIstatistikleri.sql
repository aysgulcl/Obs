SET QUOTED_IDENTIFIER ON;
GO
-- Ders programındaki kayıtlı öğrenci sayısını otomatik güncelleyen trigger
-- Tablo: OgrenciDersKayitlari
-- İşlem: AFTER INSERT, DELETE

SET QUOTED_IDENTIFIER ON;
GO
CREATE TRIGGER TRG_UpdateDersKayitIstatistikleri
ON OgrenciDersKayitlari
AFTER INSERT, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    
    -- INSERT işlemi için: Kayıt sayısını artır
    IF EXISTS (SELECT 1 FROM inserted)
    BEGIN
        UPDATE dp
        SET dp.KayitliOgrenciSayisi = dp.KayitliOgrenciSayisi + counts.NewCount
        FROM DersProgramlari dp
        INNER JOIN (
            SELECT DersProgramiId, COUNT(*) as NewCount
            FROM inserted
            GROUP BY DersProgramiId
        ) counts ON dp.Id = counts.DersProgramiId;
    END

    -- DELETE işlemi için: Kayıt sayısını azalt
    IF EXISTS (SELECT 1 FROM deleted)
    BEGIN
        UPDATE dp
        SET dp.KayitliOgrenciSayisi = CASE WHEN dp.KayitliOgrenciSayisi >= counts.DeletedCount 
                                           THEN dp.KayitliOgrenciSayisi - counts.DeletedCount 
                                           ELSE 0 END
        FROM DersProgramlari dp
        INNER JOIN (
            SELECT DersProgramiId, COUNT(*) as DeletedCount
            FROM deleted
            GROUP BY DersProgramiId
        ) counts ON dp.Id = counts.DeletedCount;
    END
END;
GO
