-- Öğrenci ders detaylarını gösteren view
-- Öğrenci bilgileri, ders bilgileri ve not bilgilerini birleştirir

CREATE VIEW VW_OgrenciDersDetaylari
AS
SELECT 
    odk.Id AS KayitId,
    odk.StudentId,
    u.UserName AS OgrenciNo,
    u.Ad AS OgrenciAd,
    u.Soyad AS OgrenciSoyad,
    u.Ad + ' ' + u.Soyad AS OgrenciAdSoyad,
    u.Email AS OgrenciEmail,
    u.Sinif AS OgrenciSinif,
    u.Bolum AS OgrenciBolum,
    odk.AkademikYil,
    odk.Donem,
    odk.DersProgramiId,
    dp.DersAdi,
    dp.Bolum AS DersBolum,
    dp.Sinif AS DersSinif,
    dp.Kredi AS DersKredi,
    dp.IsSecmeli,
    dp.Kontenjan,
    odk.Kredi AS KayitKredi,
    odk.VizeNot,
    odk.FinalNot,
    odk.ButNot,
    odk.HamNot,
    odk.HarfNotu,
    odk.Durum,
    odk.IsUstten,
    odk.IsAlttan,
    odk.KayitTarihi,
    ogretmen.Ad + ' ' + ogretmen.Soyad AS OgretmenAdSoyad,
    ogretmen.Email AS OgretmenEmail
FROM OgrenciDersKayitlari odk
INNER JOIN Kullanicilar u ON odk.StudentId = u.Id
INNER JOIN DersProgramlari dp ON odk.DersProgramiId = dp.Id
LEFT JOIN Kullanicilar ogretmen ON dp.OgretmenId = ogretmen.Id
WHERE u.IsApproved = 1;
