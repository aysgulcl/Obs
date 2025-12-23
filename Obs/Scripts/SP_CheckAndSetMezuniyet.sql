-- Öğrencinin mezuniyet durumunu kontrol eden ve gerekirse mezun yapan stored procedure
-- Parametre: @StudentId (nvarchar) - Öğrenci ID
-- İşlem: Mezuniyet koşullarını kontrol eder ve gerekirse öğrenciyi mezun yapar

CREATE PROCEDURE SP_CheckAndSetMezuniyet
    @StudentId NVARCHAR(450)
AS
BEGIN
    SET NOCOUNT ON;
    
    DECLARE @Ortalama DECIMAL(4, 2);
    DECLARE @Sinif NVARCHAR(50);
    DECLARE @Mezun BIT;
    
    -- Öğrenci bilgilerini al
    SELECT @Ortalama = Ortalama, @Sinif = Sinif, @Mezun = Mezun
    FROM Kullanicilar
    WHERE Id = @StudentId;
    
    -- Eğer öğrenci zaten mezun ise veya 4. sınıf değilse veya AGNO < 2.00 ise işlem yapma
    IF @Mezun = 1 OR @Sinif != '4. Sınıf' OR @Ortalama < 2.00
    BEGIN
        RETURN;
    END
    
    -- Zorunlu derslerin listesi (müfredat)
    -- Bu liste müfredata göre güncellenebilir
    DECLARE @ZorunluDersler TABLE (DersAdi NVARCHAR(255));
    
    -- 1. Sınıf zorunlu dersleri
    INSERT INTO @ZorunluDersler VALUES
    ('Yabancı Dil I'), ('Matematik I'), ('Fizik I'), ('Kimya'),
    ('Bilgisayar Mühendisliğine Giriş'), ('Programlamaya Giriş'), ('Bilişim Teknolojilerine Giriş'),
    ('Yabancı Dil II'), ('Matematik II'), ('Fizik II'), ('Lineer Cebir'),
    ('Ayrık Matematik'), ('Nesneye Yönelik Programlama');
    
    -- 2. Sınıf zorunlu dersleri
    INSERT INTO @ZorunluDersler VALUES
    ('Türk Dili I'), ('Atatürk İlkeleri ve İnkılap Tarihi I'), ('Diferansiyel Denklemler'),
    ('Sayısal Tasarım'), ('Veri Yapıları ve Algoritmalar'), ('Görsel Programlama'), ('Programlama Dilleri'),
    ('Türk Dili II'), ('Atatürk İlkeleri ve İnkılap Tarihi II'), ('Olasılık ve İstatistik'),
    ('Bilgisayar Organizasyonu ve Tasarım'), ('Otomata Teorisi'), ('Web Programlama'),
    ('Elektronik Devreler'), ('Sinyaller ve Sistemler');
    
    -- 3. Sınıf zorunlu dersleri
    INSERT INTO @ZorunluDersler VALUES
    ('İşletim Sistemleri'), ('Yazılım Mühendisliği'), ('Mikrodenetleyiciler'), ('Veri Tabanı Yönetim Sistemleri'),
    ('Algoritmaların Tasarımı ve Analizi'), ('Bilgisayar Ağları'), ('Paralel Programlamaya Giriş'), ('Kontrol Sistemleri');
    
    -- 4. Sınıf zorunlu dersleri
    INSERT INTO @ZorunluDersler VALUES
    ('İş Sağlığı ve Güvenliği I'), ('Seçmeli Tasarım I'), ('Mobil Programlama'),
    ('Bilgisayar Grafiği'), ('Mühendislik Ekonomisine Giriş'),
    ('Seçmeli Tasarım II'), ('Staj'), ('Bilgisayar Müh. Lab'), ('Bilgisayar Müh. Uygulamaları');
    
    -- Öğrencinin aldığı dersleri kontrol et
    -- Her zorunlu ders için, öğrencinin o dersi geçmiş olması gerekiyor
    DECLARE @EksikDersSayisi INT;
    
    SELECT @EksikDersSayisi = COUNT(*)
    FROM @ZorunluDersler zd
    WHERE NOT EXISTS (
        -- Öğrencinin bu dersi geçmiş olması gerekiyor
        SELECT 1
        FROM OgrenciDersKayitlari odk
        INNER JOIN DersProgramlari dp ON odk.DersProgramiId = dp.Id
        WHERE odk.StudentId = @StudentId
          AND LTRIM(RTRIM(dp.DersAdi)) = LTRIM(RTRIM(zd.DersAdi))
          AND odk.HarfNotu IS NOT NULL
          AND odk.HarfNotu != ''
          AND odk.HarfNotu != '-'
          AND odk.HarfNotu != 'FF'
          AND odk.HarfNotu != 'DZ'
          AND odk.HarfNotu != 'GR'
          AND odk.HarfNotu != 'M'
          AND odk.HarfNotu != 'G'
    );
    
    -- Eğer eksik ders yoksa ve AGNO >= 2.00 ise mezun yap
    IF @EksikDersSayisi = 0
    BEGIN
        UPDATE Kullanicilar
        SET Mezun = 1,
            Sinif = 'Mezun',
            MezuniyetTarihi = GETDATE()
        WHERE Id = @StudentId;
    END
END;
GO
