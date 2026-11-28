# Modül 3: Aile ve Sosyal Yaşam — Test Dokümanı

**Proje:** MyLife HUB — Profesyonel Kişisel Asistan (Cihat KAMA)  
**Kapsam:** `FR-SOS-01` .. `FR-SOS-06` ve `KT-04` kabul senaryosu  
**Modül Durumu:** ⏳ Geliştirme Planlandı (Hafta 3)  
**Tarih:** 28 Kasım 2026

---

## Fonksiyonel ve Senaryo Bazlı Test Durumları

| Test ID | İlgili İster (SRS No) | Test Senaryosu | Ön Koşullar | Test Adımları | Beklenen Sonuç | Test Türü | Durum |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **TC-SOS-01** | `FR-SOS-01` | Kişi kaydı oluşturma, düzenleme, özel not ekleme ve arşivleme | Aile ve Sosyal Yaşam modülü (`/Social`) açık | 1. "+ Kişi ekle" ile yeni kişi (ad, ilişki türü, özel not) kaydedilir.<br>2. Kişi bilgileri güncellenir.<br>3. Kişi bir geçmiş etkinlikle ilişkilendirilir.<br>4. Kişi arşivlenir. | Kişi aktif listeden çıkar; ancak geçmiş etkinlik bağlantısı görüntülenebilir olmaya devam eder. | Birim / Entegrasyon | ⏳ Planlandı |
| **TC-SOS-02** | `FR-SOS-02` | Doğum günü / yıldönümü ekleme ve yıllık / tek seferlik tekrar kuralı doğrulaması | En az bir aktif kişi kaydı mevcut | 1. Kişiye "Yıllık" tekrarlı doğum günü eklenir.<br>2. Aynı kişiye "Tek seferlik" özel gün eklenir.<br>3. Gelecek yıl görünümü sorgulanır. | Yıllık doğum günü gelecek yıl aynı tarihte listelenir; tek seferlik kayıt gelecek yıl tekrar üretmez. | Birim | ⏳ Planlandı |
| **TC-SOS-03** | `FR-SOS-03` | Önümüzdeki 30 günlük önemli günler listesi ve X gün öncesi bildirim üretimi | 10 gün sonra (7 gün önce bildirimli) ve 45 gün sonra iki önemli gün kayıtlı | 1. "Önümüzdeki 30 gün" görünümü açılır.<br>2. Tarih sırası kontrol edilir.<br>3. 7 gün öncesi bildirim zamanı simüle edilir. | 45 gün sonraki kayıt 30 günlük listede görünmez; 10 gün sonraki kayıt sırayla görünür ve 7 gün öncesinde bildirim üretir. | Birim / Entegrasyon | ⏳ Planlandı |
| **TC-SOS-04** | `FR-SOS-04` | Görüşme notu ve geçmiş etkinlik bağlantısının çift yönlü görüntülenmesi | "Murat Kaya" kişisi ve "Murat ile kahve" etkinliği mevcut | 1. Kişi kartından görüşme notu eklenip etkinliğe bağlanır.<br>2. Kişi geçmişinden kayıt açılır.<br>3. Takvim/etkinlik görünümünden aynı kayıt açılır. | "Murat ile kahve" kaydı hem kişi geçmişinden hem bağlı etkinlik görünümünden tutarlı şekilde açılır. | Entegrasyon | ⏳ Planlandı |
| **TC-SOS-05** | `FR-SOS-05`, `KT-04` | Seçilen kişi ve önemli gün için takvimdeki dolu aralıkları eleyerek boş zaman önerme ve buluşma taslağı oluşturma | Yıldönümü günü takvimde 14.00–16.00 arası dolu | 1. Yıldönümü kaydı üzerinden boş zaman önerisi istenir.<br>2. Önerilen saatler incelenir.<br>3. Bir öneri seçilir. | Dolu aralık (14.00–16.00) elenir; seçilen boş aralıkla tarih, kişi ve "Aile" kategorisi doldurulmuş etkinlik taslağı açılır. | Entegrasyon / Kabul | ⏳ Planlandı |
| **TC-SOS-06** | `FR-SOS-06`, `NFR-GIZ-01` | Kişi ve aktivite için AI destekli düzenlenebilir mesaj taslağı oluşturulması (otomatik gönderim yapmadan) | Seçili kişi ve doğum günü kaydı mevcut | 1. "Doğum günü mesaj taslağı oluştur" komutu çalıştırılır.<br>2. Üretilen metin düzenlenir.<br>3. Harici AI'ya giden veride özel notların bulunmadığı doğrulanır. | Seçilen kişiye uygun düzenlenebilir mesaj taslağı gösterilir; sistem kullanıcı yerine otomatik gönderim yapmaz; özel aile notları AI'ya gönderilmez. | Birim / Gizlilik | ⏳ Planlandı |
