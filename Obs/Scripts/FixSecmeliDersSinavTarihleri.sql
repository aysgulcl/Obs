-- Seçmeli ders grupları için mevcut sınav tarihlerini düzelt
-- Eğer bir seçmeli ders grubundaki bir ders için sınav tarihi varsa,
-- aynı grup altındaki tüm dersler için de aynı tarihi ekle

-- Önce mevcut durumu kontrol et
SELECT 
    dp.Id AS DersProgramiId,
    dp.DersAdi,
    dp.SecmeliGrupId,
    dp.Sinif,
    dp.Bolum,
    st.SinavTipi,
    st.Tarih,
    st.Saat,
    st.Salon
FROM DersProgramlari dp
LEFT JOIN SinavTarihleri st ON dp.Id = st.DersProgramiId
WHERE dp.IsSecmeli = 1 
    AND dp.SecmeliGrupId IS NOT NULL
ORDER BY dp.SecmeliGrupId, dp.DersAdi, st.SinavTipi;

-- Seçmeli ders grupları için eksik sınav tarihlerini ekle
-- Her seçmeli ders grubu için, gruptaki bir ders için sınav tarihi varsa,
-- aynı grup altındaki diğer dersler için de ekle

DECLARE @GrupId INT;
DECLARE @DersProgramiId INT;
DECLARE @SinavTipi NVARCHAR(20);
DECLARE @Tarih DATETIME;
DECLARE @Saat NVARCHAR(10);
DECLARE @Salon NVARCHAR(50);
DECLARE @Aciklama NVARCHAR(MAX);

-- Her seçmeli ders grubu için işlem yap
DECLARE grup_cursor CURSOR FOR
SELECT DISTINCT SecmeliGrupId
FROM DersProgramlari
WHERE IsSecmeli = 1 AND SecmeliGrupId IS NOT NULL;

OPEN grup_cursor;
FETCH NEXT FROM grup_cursor INTO @GrupId;

WHILE @@FETCH_STATUS = 0
BEGIN
    -- Bu grup için mevcut sınav tarihlerini bul
    DECLARE sinav_cursor CURSOR FOR
    SELECT DISTINCT 
        st.DersProgramiId,
        st.SinavTipi,
        st.Tarih,
        st.Saat,
        st.Salon,
        st.Aciklama
    FROM SinavTarihleri st
    INNER JOIN DersProgramlari dp ON st.DersProgramiId = dp.Id
    WHERE dp.IsSecmeli = 1 
        AND dp.SecmeliGrupId = @GrupId;
    
    OPEN sinav_cursor;
    FETCH NEXT FROM sinav_cursor INTO @DersProgramiId, @SinavTipi, @Tarih, @Saat, @Salon, @Aciklama;
    
    WHILE @@FETCH_STATUS = 0
    BEGIN
        -- Bu grup altındaki tüm dersler için aynı sınav tarihini ekle (eğer yoksa)
        INSERT INTO SinavTarihleri (DersProgramiId, SinavTipi, Tarih, Saat, Salon, Aciklama, OlusturmaTarihi)
        SELECT 
            dp.Id,
            @SinavTipi,
            @Tarih,
            @Saat,
            @Salon,
            @Aciklama,
            GETDATE()
        FROM DersProgramlari dp
        WHERE dp.IsSecmeli = 1
            AND dp.SecmeliGrupId = @GrupId
            AND dp.Id != @DersProgramiId  -- Zaten tarihi olan dersi hariç tut
            AND NOT EXISTS (
                SELECT 1 
                FROM SinavTarihleri st2 
                WHERE st2.DersProgramiId = dp.Id 
                    AND st2.SinavTipi = @SinavTipi
            );
        
        FETCH NEXT FROM sinav_cursor INTO @DersProgramiId, @SinavTipi, @Tarih, @Saat, @Salon, @Aciklama;
    END;
    
    CLOSE sinav_cursor;
    DEALLOCATE sinav_cursor;
    
    FETCH NEXT FROM grup_cursor INTO @GrupId;
END;

CLOSE grup_cursor;
DEALLOCATE grup_cursor;

-- Sonucu kontrol et
SELECT 
    dp.Id AS DersProgramiId,
    dp.DersAdi,
    dp.SecmeliGrupId,
    dp.Sinif,
    dp.Bolum,
    st.SinavTipi,
    st.Tarih,
    st.Saat,
    st.Salon
FROM DersProgramlari dp
LEFT JOIN SinavTarihleri st ON dp.Id = st.DersProgramiId
WHERE dp.IsSecmeli = 1 
    AND dp.SecmeliGrupId IS NOT NULL
ORDER BY dp.SecmeliGrupId, dp.DersAdi, st.SinavTipi;
