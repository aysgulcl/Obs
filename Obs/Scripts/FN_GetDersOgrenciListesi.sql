-- Belirli bir ders programı için öğrenci listesini döndüren table-valued function
-- Parametre: @DersProgramiId (int) - Ders Programı ID
-- Dönen: Tablo - Öğrenci bilgileri ve ders kayıt bilgileri

CREATE FUNCTION FN_GetDersOgrenciListesi
(
    @DersProgramiId INT
)
RETURNS TABLE
AS
RETURN
(
    SELECT 
        odk.Id AS KayitId,
        odk.StudentId,
        u.UserName AS OgrenciNo,
        u.Ad AS OgrenciAd,
        u.Soyad AS OgrenciSoyad,
        u.Ad + ' ' + u.Soyad AS OgrenciAdSoyad,
        u.Email AS OgrenciEmail,
        u.Sinif AS OgrenciSinif,
        odk.AkademikYil,
        odk.Donem,
        odk.VizeNot,
        odk.FinalNot,
        odk.ButNot,
        odk.HamNot,
        odk.HarfNotu,
        odk.Durum,
        odk.Kredi,
        odk.KayitTarihi
    FROM OgrenciDersKayitlari odk
    INNER JOIN Kullanicilar u ON odk.StudentId = u.Id
    WHERE odk.DersProgramiId = @DersProgramiId
        AND u.IsApproved = 1
);
