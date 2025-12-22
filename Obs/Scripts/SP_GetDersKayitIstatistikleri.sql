-- Ders kayıt istatistiklerini getiren stored procedure
-- Parametre: @AkademikYil (int), @Donem (int)
-- Dönen: Her ders için kayıt sayısı, kontenjan, doluluk oranı

CREATE PROCEDURE SP_GetDersKayitIstatistikleri
    @AkademikYil INT,
    @Donem INT
AS
BEGIN
    SET NOCOUNT ON;
    
    SELECT 
        dp.Id AS DersProgramiId,
        dp.DersAdi,
        dp.Bolum,
        dp.Sinif,
        dp.Kontenjan,
        COUNT(odk.Id) AS KayitliOgrenciSayisi,
        CASE 
            WHEN dp.Kontenjan > 0 THEN CAST(COUNT(odk.Id) * 100.0 / dp.Kontenjan AS DECIMAL(5, 2))
            ELSE 0
        END AS DolulukOrani,
        dp.IsSecmeli,
        u.Ad + ' ' + u.Soyad AS OgretmenAdSoyad
    FROM DersProgramlari dp
    LEFT JOIN OgrenciDersKayitlari odk ON dp.Id = odk.DersProgramiId 
        AND odk.AkademikYil = @AkademikYil 
        AND odk.Donem = @Donem
    LEFT JOIN Kullanicilar u ON dp.OgretmenId = u.Id
    WHERE dp.Donem = @Donem
    GROUP BY dp.Id, dp.DersAdi, dp.Bolum, dp.Sinif, dp.Kontenjan, dp.IsSecmeli, u.Ad, u.Soyad
    ORDER BY dp.DersAdi;
END;
