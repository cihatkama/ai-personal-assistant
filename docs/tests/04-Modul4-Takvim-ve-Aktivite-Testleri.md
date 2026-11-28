# Modül 4: Takvim ve Aktivite Planlama — Test Dokümanı

**Proje:** MyLife HUB — Profesyonel Kişisel Asistan (Cihat KAMA)  
**Kapsam:** `FR-TAK-01` .. `FR-TAK-07`, `KT-02` ve `KT-04` kabul senaryoları  
**Modül Durumu:** ⏳ Geliştirme Planlandı (Hafta 4)  
**Tarih:** 28 Kasım 2026

---

## Fonksiyonel ve Senaryo Bazlı Test Durumları

| Test ID | İlgili İster (SRS No) | Test Senaryosu | Ön Koşullar | Test Adımları | Beklenen Sonuç | Test Türü | Durum |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **TC-TAK-01** | `FR-TAK-01` | Etkinlik oluşturma, geçersiz zaman aralığının reddi, düzenleme ve silme | Takvim modülü (`/Calendar`) açık | 1. Başlangıç `15.00`, bitiş `14.00` ile etkinlik eklenmeye çalışılır.<br>2. Başlangıç `14.00`, bitiş `15.00` ile geçerli etkinlik kaydedilir.<br>3. Etkinlik `16.00–17.00` aralığına düzenlenir.<br>4. Silme işlemi doğrulanır. | Başlangıçtan önce biten kayıt reddedilir; geçerli kayıt oluşturulur, düzenlenince haftalık görünümde `16.00–17.00` aralığına taşınır ve silindiğinde takvimden kalkar. | Birim / UI | ⏳ Planlandı |
| **TC-TAK-02** | `FR-TAK-02` | Günlük ve haftalık takvimde kategoriye göre (İş / Aile / Kişisel) filtreleme ve detay açma | İş, Aile ve Kişisel kategorilerinde en az birer etkinlik mevcut | 1. Haftalık görünümde "Aile" filtresi seçilir.<br>2. Listelenen etkinlikler kontrol edilir.<br>3. Bir etkinlik kartına tıklanır. | Yalnızca "Aile" kategorisindeki etkinlikler görünür; etkinliğe tıklanınca yer, saat, kategori ve not detayları açılır. | UI / Entegrasyon | ⏳ Planlandı |
| **TC-TAK-03** | `FR-TAK-03`, `NFR-YER-01` | Türkçe doğal dildeki göreli tarih ve saatin kullanıcı saat diliminde (`Europe/Istanbul`) çözülmesi | Referans tarih 23 Kasım 2026 (Pazartesi), saat dilimi `Europe/Istanbul` | 1. Asistana `"Cuma 14.00'te toplantı"` komutu verilir.<br>2. Oluşan etkinlik taslağı incelenir. | Taslakta tarih `27.11.2026`, saat `14.00` ve başlık `"Toplantı"` olarak doğru çözümlenir. | Birim / AI | ⏳ Planlandı |
| **TC-TAK-04** | `FR-TAK-04` | Çakışma tespiti, süreye uygun alternatif saat önerisi ve sınır saat kuralı | `15.00–16.00` arasında mevcut toplantı var, `16.00–17.00` boş | 1. `15.00–15.30` aralığına yeni görüşme eklenmeye çalışılır.<br>2. Çakışma uyarısı ve alternatif saat önerisi incelenir.<br>3. `16.00–16.30` aralığına etkinlik eklenir. | `15.00–15.30` çakışma uyarısı verir ve `16.00` alternatifini önerir; `16.00`'da başlayan etkinlik `16.00`'da bitenle çakışma üretmez. | Birim / UI | ⏳ Planlandı |
| **TC-TAK-05** | `FR-TAK-05` | Etkinlik taşındığında hatırlatmanın güncellenmesi ve silindiğinde iptal edilmesi | `15.00` etkinliğine 30 dakika öncesi (`14.30`) hatırlatma tanımlı | 1. Etkinlik `16.00`'ya taşınır ve hatırlatma zamanı kontrol edilir.<br>2. Etkinlik silinir ve bekleyen hatırlatmalar kontrol edilir. | Etkinlik `16.00`'ya taşınınca hatırlatma `15.30`'a güncellenir; etkinlik silindiğinde bekleyen hatırlatma iptal edilir. | Birim / Entegrasyon | ⏳ Planlandı |
| **TC-TAK-06** | `FR-TAK-06`, `KT-02` | Tamamlanmış etkinliğin not ve belgelerle Kişisel Bilgi Merkezi'ne mükerrer olmadan aktarılması | "Kamu Verisi Çalıştayı" etkinliği tamamlanmış, not ve belge ekli | 1. Etkinlik "Arşive aktar" ile Kişisel Bilgi Merkezi'ne kaydedilir.<br>2. Aynı işlem ikinci kez tetiklenir.<br>3. Arşivden etkinlik bağlantısı açılır. | İkinci aktarımda yeni kopya oluşmaz; arşivdeki kayıttan etkinlik, not ve belge eksiksiz açılır. | Entegrasyon / Kabul | ⏳ Planlandı |
| **TC-TAK-07** | `FR-TAK-07` | Harici takvim eşitlemesinde aynı dış kimlikli etkinliğin güncellenmesi (kopya oluşturmadan) | Harici takvim kaynağı (ICS / API) bağlı | 1. Dış takvim ilk kez eşitlenir.<br>2. Aynı dış kimliğe (`ExternalId`) sahip etkinliğin saati dış kaynakta değiştirilip tekrar eşitlenir. | Yeni kopya etkinlik oluşmaz; mevcut kayıt yeni saatiyle güncellenir. | Entegrasyon | ⏳ Planlandı |
