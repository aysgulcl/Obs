"""
PDF İngilizce-Türkçe Çeviri Scripti
Bu script PDF dosyasındaki İngilizce metinleri Türkçeye çevirir ve yeni bir PDF oluşturur.
"""

import sys
import os

def check_and_install_dependencies():
    """Gerekli kütüphaneleri kontrol et ve yükle"""
    required_packages = ['PyPDF2', 'reportlab', 'googletrans==4.0.0rc1']
    missing_packages = []
    
    for package in required_packages:
        try:
            __import__(package.lower().split('==')[0])
        except ImportError:
            missing_packages.append(package)
    
    if missing_packages:
        print("Eksik kütüphaneler tespit edildi. Yükleniyor...")
        for package in missing_packages:
            print(f"  {package} yükleniyor...")
            os.system(f'pip install "{package}"')
        print("\nKütüphaneler yüklendi. Script tekrar çalıştırılacak...\n")
        return True
    return False

# Önce kütüphaneleri kontrol et
# if check_and_install_dependencies():
#    print("Lütfen scripti tekrar çalıştırın: python translate_pdf.py")
#    sys.exit(0)

try:
    from PyPDF2 import PdfReader, PdfWriter
    from reportlab.lib.pagesizes import letter, A4
    from reportlab.lib.styles import getSampleStyleSheet, ParagraphStyle
    from reportlab.lib.units import inch
    from reportlab.platypus import SimpleDocTemplate, Paragraph, Spacer, PageBreak
    from reportlab.pdfbase import pdfmetrics
    from reportlab.pdfbase.ttfonts import TTFont
    from googletrans import Translator
except ImportError as e:
    print(f"Kütüphane yükleme hatası: {e}")
    print("\nLütfen şu komutu çalıştırın:")
    print("pip install PyPDF2 reportlab googletrans==4.0.0rc1")
    sys.exit(1)

def translate_text(text, translator):
    """Metni İngilizce'den Türkçe'ye çevirir"""
    if not text or not text.strip():
        return ""
    
    try:
        # Metni paragraflara böl
        paragraphs = text.split('\n\n')
        translated_paragraphs = []
        
        for para in paragraphs:
            if para.strip():
                # Cümleleri çevir
                result = translator.translate(para.strip(), src='en', dest='tr')
                translated_paragraphs.append(result.text)
        
        return '\n\n'.join(translated_paragraphs)
    except Exception as e:
        print(f"Çeviri hatası: {e}")
        return text

def extract_text_from_pdf(pdf_path):
    """PDF'den metni çıkarır ve sayfa sayfa döndürür"""
    pages_text = []
    try:
        reader = PdfReader(pdf_path)
        print(f"PDF açıldı. Toplam sayfa sayısı: {len(reader.pages)}\n")
        
        for i, page in enumerate(reader.pages, 1):
            try:
                text = page.extract_text()
                pages_text.append((i, text))
                print(f"Sayfa {i} okundu...")
            except Exception as e:
                print(f"Sayfa {i} okunurken hata: {e}")
                pages_text.append((i, ""))
        
        return pages_text
    except Exception as e:
        print(f"PDF okuma hatası: {e}")
        return []

def create_translated_pdf(pages_data, output_path):
    """Çevrilmiş metinleri içeren yeni PDF oluşturur"""
    translator = Translator()
    
    # PDF oluştur
    doc = SimpleDocTemplate(
        output_path,
        pagesize=A4,
        rightMargin=72,
        leftMargin=72,
        topMargin=72,
        bottomMargin=72
    )
    
    # Stil ayarları
    styles = getSampleStyleSheet()
    title_style = ParagraphStyle(
        'CustomTitle',
        parent=styles['Heading1'],
        fontSize=14,
        textColor='#000000',
        spaceAfter=12,
        alignment=1  # Ortala
    )
    body_style = ParagraphStyle(
        'CustomBody',
        parent=styles['Normal'],
        fontSize=11,
        leading=14,
        spaceAfter=12
    )
    
    story = []
    
    for page_num, text in pages_data:
        if text.strip():
            # Sayfa başlığı
            story.append(Paragraph(f"<b>Sayfa {page_num}</b>", title_style))
            story.append(Spacer(1, 0.2*inch))
            
            # Metni çevir
            print(f"Sayfa {page_num} çevriliyor...")
            translated_text = translate_text(text, translator)
            
            # Çevrilmiş metni ekle
            # Paragrafları böl
            paragraphs = translated_text.split('\n\n')
            for para in paragraphs:
                if para.strip():
                    # HTML karakterlerini temizle ve Paragraph'a uygun formata çevir
                    para_clean = para.replace('<', '&lt;').replace('>', '&gt;')
                    para_clean = para_clean.replace('&', '&amp;')
                    story.append(Paragraph(para_clean, body_style))
                    story.append(Spacer(1, 0.1*inch))
            
            # Sayfa sonu
            story.append(PageBreak())
            print(f"Sayfa {page_num} tamamlandı.\n")
        else:
            story.append(Paragraph(f"<b>Sayfa {page_num} (Boş)</b>", title_style))
            story.append(PageBreak())
    
    # PDF'i oluştur
    doc.build(story)
    print(f"\nÇeviri tamamlandı! Dosya kaydedildi: {output_path}")

def main():
    # PDF dosya yolu
    # pdf_path = r"C:\Users\ayseg\Desktop\Yapay Sinir Ağları.pdf"
    # output_path = r"C:\Users\ayseg\Desktop\Yapay Sinir Ağları - Türkçe Çeviri.pdf"
    pdf_path = "Yapay Sinir Ağları.pdf"
    output_path = "Yapay Sinir Ağları - Türkçe Çeviri.pdf"
    
    # Dosya kontrolü
    if not os.path.exists(pdf_path):
        print(f"HATA: Dosya bulunamadı: {pdf_path}")
        return
    
    print("=" * 60)
    print("PDF İngilizce-Türkçe Çeviri Aracı")
    print("=" * 60)
    print(f"Kaynak dosya: {pdf_path}")
    print(f"Çıktı dosya: {output_path}\n")
    
    # PDF'den metni çıkar
    pages_data = extract_text_from_pdf(pdf_path)
    
    if not pages_data:
        print("PDF'den metin çıkarılamadı!")
        return
    
    # Çevir ve PDF oluştur
    print("\nÇeviri işlemi başlıyor...\n")
    create_translated_pdf(pages_data, output_path)
    
    print("\n" + "=" * 60)
    print("İşlem tamamlandı!")
    print("=" * 60)

if __name__ == "__main__":
    main()



