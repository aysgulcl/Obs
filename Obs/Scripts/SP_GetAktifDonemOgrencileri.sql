-- Aktif dönemdeki öğrencileri getiren stored procedure
-- Parametre: @AkademikYil (int), @Donem (int)
-- Dönen: Aktif dönemde ders kaydı olan öğrenciler

CREATE PROCEDURE SP_GetAktifDonemOgrencileri
    @AkademikYil INT,
    @Donem INT
AS
BEGIN
    SET NOCOUNT ON;
    
    SELECT DISTINCT
        u.Id AS StudentId,
        u.UserName AS OgrenciNo,
        u.Ad,
        u.Soyad,
        u.Ad + ' ' + u.Soyad AS AdSoyad,
        u.Email,
        u.Sinif,
        u.Bolum,
        u.Ortalama,
        COUNT(DISTINCT odk.DersProgramiId) AS ToplamDersSayisi,
        SUM(odk.Kredi) AS ToplamKredi
    FROM Kullanicilar u
    INNER JOIN OgrenciDersKayitlari odk ON u.Id = odk.StudentId
    WHERE odk.AkademikYil = @AkademikYil
        AND odk.Donem = @Donem
        AND u.IsApproved = 1
    GROUP BY u.Id, u.UserName, u.Ad, u.Soyad, u.Email, u.Sinif, u.Bolum, u.Ortalama
    ORDER BY u.Soyad, u.Ad;
END;
