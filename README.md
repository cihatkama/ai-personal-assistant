# MyLife HUB — Yapay Zekâ Destekli Profesyonel Kişisel Asistan

C# / .NET 10 (ASP.NET Core MVC) tabanlı, modüler mimariyle geliştirilen kişisel yaşam asistanı web uygulaması.  
Gereksinimler ve örnek ekran tasarımları `../files/Kisisel_Asistan_SRS.docx` ve `../files/Kisisel_Asistan_5_Modul_Ekranlari-3.pdf` dokümanlarına dayanmaktadır.

## Proje Mimarisi

```text
ai-personal-assistant/
├── MyLifeHub.slnx
├── .vscode/                         # VS Code F5 debug & dotnet watch ayarları
└── src/
    ├── MyLifeHub.Domain/            # Modül bazlı varlıklar (Entities) ve enum'lar
    ├── MyLifeHub.Application/       # Arayüzler (AI, Gizlilik Filtresi, Dosya Depolama) ve servis kontratları
    ├── MyLifeHub.Infrastructure/    # Google Gemini API istemcisi, dosya doğrulama, kalıcılık (DB)
    └── MyLifeHub.Web/               # ASP.NET Core 10 MVC arayüzü, 6 sekme (Bugün + 5 Modül) ve API'ler
```

## Kurulum ve Çalıştırma (VS Code)

1. Projeyi VS Code ile açın (`ai-personal-assistant` klasörü).
2. Google Gemini API anahtarınızı **kaynak koda yazmadan** .NET User Secrets ile kaydedin:
   ```powershell
   dotnet user-secrets set "Gemini:ApiKey" "BURAYA_GOOGLE_GEMINI_API_KEY" --project src/MyLifeHub.Web/MyLifeHub.Web.csproj
   ```
   İsteğe bağlı olarak kullanılacak modeli de özelleştirebilirsiniz (varsayılan: `gemini-3.8-flash`):
   ```powershell
   dotnet user-secrets set "Gemini:Model" "gemini-3.8-flash" --project src/MyLifeHub.Web/MyLifeHub.Web.csproj
   ```
3. Uygulamayı başlatın:
   - VS Code içinde `F5` tuşuna basarak (`MyLifeHub.Web (Launch)`), **veya**
   - Terminalden:
     ```powershell
     dotnet watch run --project src/MyLifeHub.Web/MyLifeHub.Web.csproj
     ```
4. Tarayıcıda `http://localhost:5214` adresini açın ve varsayılan geliştirme hesabıyla giriş yapın:
   - **E-posta:** `cihat@mylifehub.local`
   - **Parola:** `MyLifeHub123!`
   - Yeni hesap açmak için `/Account/Register` sayfasını kullanabilirsiniz.
5. Otomatik testleri çalıştırmak için:
   ```powershell
   dotnet test tests/MyLifeHub.Tests/MyLifeHub.Tests.csproj
   ```

## Haftalık Modül Geliştirme Planı

| Hafta | Modül | Kapsam (SRS) | Durum |
| :--- | :--- | :--- | :--- |
| **Hazırlık** | Çekirdek & Bugün Paneli | Çözüm iskeleti, 6 sekmeli arayüz, Gemini API istemcisi, gizlilik filtresi (`NFR-GIZ-01`), Türkçe yerelleştirme (`NFR-YER-01`) | ✅ Taslak Hazır |
| **Hafta 1** | Modül 1: Web Sitem (Site Stüdyosu) | CV (PDF/DOCX) ayrıştırma, profil düzenleme, önizleme, onaylı yayın/geri alma, ziyaretçi görünümü, ziyaretçi AI soru-cevap (`FR-WEB-01..08`) | ✅ Tamamlandı |
| **Hafta 2** | Modül 2: Finans ve Üyelikler | CSV/Excel/PDF ekstre içe aktarma, mükerrer kontrolü, kategori & net harcama, 3 aylık tekrar eden üyelik/anomali tespiti, bütçe uyarıları (`FR-FIN-01..08`) | ⏳ Planlandı |
| **Hafta 3** | Modül 3: Aile ve Sosyal Yaşam | Yakın çevre rehberi, önemli günler (30 günlük görünüm & bildirim), buluşma notları, AI boş zaman ve mesaj taslağı (`FR-SOS-01..06`) | ⏳ Planlandı |
| **Hafta 4** | Modül 4: Takvim ve Aktiviteler | İş/Aile/Kişisel takvim, Türkçe doğal dil tarih çözümü, çakışma & alternatif saat önerisi, hatırlatma, arşive aktarma (`FR-TAK-01..07`) | ⏳ Planlandı |
| **Hafta 5** | Modül 5: Kişisel Bilgi Merkezi | Belge/not/aktivite arşivi, koleksiyonlar, kaynaklı doğal dil araması, önizleme, OCR ve çapraz modül AI yanıtları (`FR-BIL-01..09`) | ⏳ Planlandı |

## Temel Tasarım İlkeleri (NFR)
- **Gizlilik (`NFR-GIZ-01`):** Harici AI servisine (Gemini) yalnızca izin verilen ve maskelenmiş alanlar gönderilir.
- **Kesintisiz Kullanım (`NFR-AI-02`):** Gemini API anahtarı girilmemişse veya erişilemezse uygulama çalışmaya devam eder; kullanıcıya anlaşılır bir durum mesajı gösterilir.
- **Dosya Güvenliği (`NFR-GUV-02`):** Yüklemeler 20 MB sınırı ve izin verilen dosya türleri ile doğrulanır.
- **Yerelleştirme (`NFR-YER-01`):** `tr-TR` tarih/para biçimi (`₺`) ve `Europe/Istanbul` saat dilimi varsayılandır.
