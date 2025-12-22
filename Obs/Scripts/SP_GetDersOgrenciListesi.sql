-- Belirli bir dersin öğrenci listesini getiren stored procedure
-- Parametre: @DersProgramiId (int), @AkademikYil (int), @Donem (int)
-- Dönen: Derse kayıtlı öğrenciler ve not bilgileri

CREATE PROCEDURE SP_GetDersOgrenciListesi
    @DersProgramiId INT,
    @AkademikYil INT,
    @Donem INT
AS
BEGIN
    SET NOCOUNT ON;
    
    SELECT 
        u.Id AS StudentId,
        u.UserName AS OgrenciNo,
        u.Ad,
        u.Soyad,
        u.Ad + ' ' + u.Soyad AS AdSoyad,
        u.Email,
        u.Sinif,
        odk.Id AS KayitId,
        odk.VizeNot,
        odk.FinalNot,
        odk.ButNot,
        odk.HamNot,
        odk.HarfNotu,
        odk.Durum,
        odk.Kredi,
        odk.KayitTarihi,
        dp.DersAdi,
        dp.Bolum
    FROM OgrenciDersKayitlari odk
    INNER JOIN Kullanicilar u ON odk.StudentId = u.Id
    INNER JOIN DersProgramlari dp ON odk.DersProgramiId = dp.Id
    WHERE odk.DersProgramiId = @DersProgramiId
        AND odk.AkademikYil = @AkademikYil
        AND odk.Donem = @Donem
        AND u.IsApproved = 1
    ORDER BY u.Soyad, u.Ad;
END;
