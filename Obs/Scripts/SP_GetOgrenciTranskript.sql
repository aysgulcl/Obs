-- Öğrenci transkript bilgilerini getiren stored procedure
-- Parametre: @StudentId (nvarchar) - Öğrenci ID
-- Dönen: Öğrencinin tüm ders kayıtları, harf notları ve kredileri

CREATE PROCEDURE SP_GetOgrenciTranskript
    @StudentId NVARCHAR(450)
AS
BEGIN
    SET NOCOUNT ON;
    
    SELECT 
        odk.Id,
        odk.StudentId,
        odk.AkademikYil,
        odk.Donem,
        dp.DersAdi,
        dp.Bolum,
        dp.Sinif,
        odk.Kredi,
        odk.VizeNot,
        odk.FinalNot,
        odk.ButNot,
        odk.HamNot,
        odk.HarfNotu,
        odk.Durum,
        odk.IsSecmeli,
        odk.IsUstten,
        odk.IsAlttan,
        odk.KayitTarihi,
        u.Ad + ' ' + u.Soyad AS OgrenciAdSoyad,
        u.UserName AS OgrenciNo
    FROM OgrenciDersKayitlari odk
    INNER JOIN DersProgramlari dp ON odk.DersProgramiId = dp.Id
    INNER JOIN Kullanicilar u ON odk.StudentId = u.Id
    WHERE odk.StudentId = @StudentId
    ORDER BY odk.AkademikYil DESC, odk.Donem DESC, dp.DersAdi;
END;
