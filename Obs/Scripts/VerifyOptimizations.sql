-- Verifikasyon Scripti: Pre-calculated alanların doğruluğunu kontrol et

-- 1. Ders Kayıt Sayıları Kontrolü
SELECT 
    DersAdi, 
    KayitliOgrenciSayisi as PreCalculated,
    (SELECT COUNT(*) FROM OgrenciDersKayitlari WHERE DersProgramiId = dp.Id) as ActualCount,
    CASE WHEN KayitliOgrenciSayisi = (SELECT COUNT(*) FROM OgrenciDersKayitlari WHERE DersProgramiId = dp.Id) 
         THEN 'OK' ELSE 'MISMATCH' END as Status
FROM DersProgramlari dp
WHERE EXISTS (SELECT 1 FROM OgrenciDersKayitlari WHERE DersProgramiId = dp.Id);

-- 2. Öğrenci Ortalama Kontrolü (Sadece Notu Olanlar)
SELECT TOP 10
    Email,
    Ortalama as PreCalculatedGPA,
    AkademikDurum
FROM Kullanicilar
WHERE Ortalama > 0;
