-- Öğrenci ders kayıtlarındaki değişiklikleri loglayan audit trigger
-- Tablo: OgrenciDersKayitlari
-- İşlem: AFTER INSERT, UPDATE, DELETE
-- Not: Audit tablosu yoksa oluşturulmalı (migration'da oluşturulacak)

CREATE TRIGGER TRG_AuditOgrenciDersKayitlari
ON OgrenciDersKayitlari
AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    
    -- Audit tablosu yoksa oluştur
    IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'OgrenciDersKayitlariAudit')
    BEGIN
        CREATE TABLE OgrenciDersKayitlariAudit (
            Id INT IDENTITY(1,1) PRIMARY KEY,
            KayitId INT,
            StudentId NVARCHAR(450),
            DersProgramiId INT,
            IslemTipi NVARCHAR(10), -- INSERT, UPDATE, DELETE
            EskiHarfNotu NVARCHAR(10),
            YeniHarfNotu NVARCHAR(10),
            EskiVizeNot INT,
            YeniVizeNot INT,
            EskiFinalNot INT,
            YeniFinalNot INT,
            EskiDurum NVARCHAR(50),
            YeniDurum NVARCHAR(50),
            IslemTarihi DATETIME DEFAULT GETDATE(),
            KullaniciAdi NVARCHAR(256)
        );
    END;
    
    -- INSERT işlemi
    IF EXISTS (SELECT * FROM inserted) AND NOT EXISTS (SELECT * FROM deleted)
    BEGIN
        INSERT INTO OgrenciDersKayitlariAudit (
            KayitId, StudentId, DersProgramiId, IslemTipi,
            YeniHarfNotu, YeniVizeNot, YeniFinalNot, YeniDurum, IslemTarihi
        )
        SELECT 
            Id, StudentId, DersProgramiId, 'INSERT',
            HarfNotu, VizeNot, FinalNot, Durum, GETDATE()
        FROM inserted;
    END;
    
    -- UPDATE işlemi
    IF EXISTS (SELECT * FROM inserted) AND EXISTS (SELECT * FROM deleted)
    BEGIN
        INSERT INTO OgrenciDersKayitlariAudit (
            KayitId, StudentId, DersProgramiId, IslemTipi,
            EskiHarfNotu, YeniHarfNotu,
            EskiVizeNot, YeniVizeNot,
            EskiFinalNot, YeniFinalNot,
            EskiDurum, YeniDurum,
            IslemTarihi
        )
        SELECT 
            i.Id, i.StudentId, i.DersProgramiId, 'UPDATE',
            d.HarfNotu, i.HarfNotu,
            d.VizeNot, i.VizeNot,
            d.FinalNot, i.FinalNot,
            d.Durum, i.Durum,
            GETDATE()
        FROM inserted i
        INNER JOIN deleted d ON i.Id = d.Id
        WHERE i.HarfNotu != d.HarfNotu 
            OR i.VizeNot != d.VizeNot 
            OR i.FinalNot != d.FinalNot 
            OR i.Durum != d.Durum;
    END;
    
    -- DELETE işlemi
    IF EXISTS (SELECT * FROM deleted) AND NOT EXISTS (SELECT * FROM inserted)
    BEGIN
        INSERT INTO OgrenciDersKayitlariAudit (
            KayitId, StudentId, DersProgramiId, IslemTipi,
            EskiHarfNotu, EskiVizeNot, EskiFinalNot, EskiDurum, IslemTarihi
        )
        SELECT 
            Id, StudentId, DersProgramiId, 'DELETE',
            HarfNotu, VizeNot, FinalNot, Durum, GETDATE()
        FROM deleted;
    END;
END;
