# Verilerinizi ERP'ye taşıma

Başka bir programdan veya kendi tablolarından geçen firmalar içindir. [English](migrate.md)

Verileriniz tek bir Excel dosyasına girer. ERP dosyayı kontrol eder, nelerin değişeceğini gösterir ve yalnızca bütün satırlar doğruysa kaydeder.

> Bu bir prototiptir. Taşımayı verilerinizin bir kopyasıyla deneyin ve eski sisteminizi çalışır tutun. Gerçek firma verilerini başkalarının erişebildiği bir bilgisayara koymayın.

## Neler taşınabilir

| Veriniz | Nasıl |
|---|---|
| Bölümler, taşıma bilgileriyle tedarikçiler, parçalar, ürün ağaçları, alış fiyatları, genel satış fiyatları, stok | Excel dosyası |
| Döviz kurları | Excel dosyasından önce **Kayıtlar > Kurlar ve saat ücretleri** |
| Müşteriler, müşteriye özel fiyatlar, çalışanlar, iş merkezleri, hatlar ve vardiyalar | **Kayıtlar**, elle |
| Üretim adımları ve parça resimleri | **Stok kartları**, elle |
| Açık müşteri siparişleri | **Siparişler**, elle |
| İlk gündeki müşteri ve tedarikçi bakiyeleri | **Alacak ve borçlar**, elle |
| Açık satın alma siparişleri | Eski numarası ve tarihiyle aktarılamaz. **Tedarik** ekranında önerilen alımı sipariş edin, sonra **Tarihi değiştir** ile tarihini girin. |
| Eski siparişler, faturalar, stok hareketleri ve muhasebe kayıtları | Taşınmaz. Geriye dönük bakabilmek için eski sistemi veya bir kopyasını saklayın. |

## 1. Örnek fabrika olmadan başlatın

ERP normalde uydurma bir bisiklet fabrikasıyla başlar. Kendi verileriniz için boş başlatın.

**Bu işlem, bu bilgisayardaki ERP'ye girilmiş her şeyi siler.** Bir kısmı gerekliyse önce [yedek alın](#yedek).

- **Mac ve Linux:** `sh start.sh empty` çalıştırın ve `yes` yazın.
- **Windows:** `.env` dosyasına `START_WITH=empty` yazın, sonra `docker compose down -v` ve `docker compose up --build --detach` çalıştırın.

`admin@demo.local` kullanıcısı ve `.env` dosyasındaki parolayla girin (değiştirmediyseniz `erp-test-2026`). Yalnızca bu kullanıcı vardır. Sonra:

1. **Kayıtlar > Şirket bilgileri** bölümüne firmanızı girin.
2. Dövizle alıyor veya satıyorsanız kuru **Kayıtlar > Kurlar ve saat ücretleri** bölümüne girin.

## 2. Listeleri eski sisteminizden alın

Çoğu program listeleri Excel veya CSV olarak kaydedebilir. Şunlar gerekir:

- birimleriyle stok veya malzeme listesi
- miktarlarıyla ürün ağaçları (reçeteler)
- tedarikçi listesi
- son alış fiyatları ve satış fiyat listesi
- eldeki stok

Liste CSV dosyasıysa çift tıklayarak açmayın, çünkü Excel `00123` gibi kodların başındaki sıfırları siler. **Veri > Metinden/CSV'den** seçeneğini kullanın ve kod sütunlarını **Metin** yapın.

## 3. Listeleri temizleyin

ERP'nin ne kadar iyi çalışacağını bu adım belirler. Kopyalamadan önce yapın.

- **Her parçaya tek kod.** Tekrarları birleştirin. Parçalarda, ürün ağaçlarında, fiyatlarda ve stokta aynı kod kullanılmalıdır.
- **Artık kullanmadıklarınızı almayın.**
- **Stokta tuttuğunuz her şey bir parçadır:** ham madde, satın alınan parça, yarı mamul ve mamul.
- **Her parçaya tek stok birimi.** Ürün ağaçları ve stok bu birimi kullanır. Başka birimle alıyorsanız alış birimini ve içindeki stok miktarını doldurun.
- **Birimler** adet, set, çift, m, m², m³, kg, g veya l olabilir.

## 4. Excel dosyasını doldurun

ERP'de **Kayıtlar > Excel'den aktar** bölümünü açıp **Excel şablonunu indir** düğmesine basın. İlk sayfası her sütunu açıklar. Dolu bir örnek görmek için ERP'yi örnek fabrikayla çalıştırıp **ERP'deki verilerle indir** seçin.

Hücre biçimleri bozulmasın diye sütunlarınızı **Özel Yapıştır > Değerler** ile yapıştırın. Sayfa ve sütun adlarını değiştirmeyin.

| Sayfa | Bilmeniz gereken | Diğer adları |
|---|---|---|
| Bölümler | Ürettiğiniz her parçanın bir üretim bölümü olmalı. Tür üretim, destek veya yönetimdir. | Kısım, atölye |
| Tedarikçiler | Taşıma ve yol süresi gerekir. Deniz ve hava için tedarikçiyi iki satır yazın. | Satıcı, cari |
| Parçalar | Tür **Üretilen** veya **Satın alınan** olur. | Malzeme, stok kartı |
| Ürün ağacı | Bir ürünün her parçası için bir satır. Bisikletteki tekerlek bir satırdır, tekerleğin parçaları tekerleğin satırlarıdır. | Reçete, BOM |
| Alış fiyatları | KDV hariç, bir alış birimi için. Tedarik süresine yol süresi dahil değildir. | Tedarikçi fiyat listesi |
| Satış fiyatları | KDV hariç, bir stok birimi için. | Fiyat listesi |
| Stok | Bütün raf ve depoların toplamı. Her parçayı bir kez yazın. | Eldeki miktar, sayım |

Gerekmeyen sayfalar boş kalabilir.

**Önce küçük deneyin.** Bir ürünü bütün parçalarıyla yükleyip sonuca bakın. Sonra gerisini doldurun.

## 5. Kontrol edin ve kaydedin

1. **Kayıtlar > Excel'den aktar** bölümünde dosyanızı seçin. Henüz hiçbir şey kaydedilmez.
2. Sorun varsa ERP her birinin sayfasını, satırını ve sütununu gösterir. Excel'de düzeltin, kaydedin ve dosyayı yeniden seçin.
3. Dosya doğruysa yeni kayıt sayılarını kendi listelerinizle karşılaştırın.
4. **ERP'ye kaydet** düğmesine basın.

Nasıl çalışır:

- **Ya hepsi ya hiçbiri.** Tek bir sorun varsa hiçbir satır kaydedilmez.
- **Yeniden yükleyebilirsiniz.** Var olan kod güncellenir, boş hücre ERP'deki bilgiyi korur.
- **Hiçbir şey silinmez.** Dosyadan çıkardığınız satır ERP'de kalır. Onu ekrandan kaldırın.
- Değişen fiyat, başlangıç yazmadıysanız bugünden itibaren geçerlidir. Değişen ürün ağacı her zaman bugünden itibaren geçerlidir.
- Dosya en fazla 10 MB ve 50.000 satır olabilir. Daha büyüğünü, sayfaların sırasıyla parça parça yükleyin.

## 6. Ekranlarda tamamlayın

1. **Kayıtlar > Bölümler ve hatlar:** iş merkezleri, hatlar ve vardiyalar. Saat ücretleri **Kurlar ve saat ücretleri** bölümündedir.
2. **Stok kartları:** ürettiğiniz her ürünün üretim adımları. Bunlar olmadan plan, üretimin ne kadar süreceğini bilemez ve işçilik maliyeti eksik kalır.
3. **Kayıtlar:** müşteriler ve çalışanlar.
4. **Siparişler:** açık müşteri siparişleri.
5. **Alacak ve borçlar:** müşteri ve tedarikçilerin açık bakiyeleri.
6. **Kullanıcılar:** ERP'yi kullanacak herkese doğru rolle bir hesap.
7. **Maliyetler:** faturaları ve diğer giderleri bölümlere işleyin, destek giderlerini paylaştırın ve saat başı genel gider payını onaylayın.

## 7. Sonucu kontrol edin

- İyi bildiğiniz üç ürünü açın. Ürün ağacındaki parçalar ve miktarlar doğru mu?
- Maliyetleri beklediğinize yakın mı? Çok farklıysa önce birimlere, sonra fiyatlara ve kura bakın.
- On parçanın stoğunu rafla karşılaştırın.
- **Tedarik** ekranında önerilen alımlara bakın. Şaşırtıcı bir öneri çoğunlukla yanlış süre, birim veya stok demektir.

## 8. Geçiş günü

Ana verileri günler önce, stoğu en son yükleyin:

1. Mal hareketlerini durdurun. Süren işleri bitirin veya kullanılmayan parçaları rafa geri koyun.
2. Stoğu sayın.
3. Yalnızca **Stok** sayfası dolu bir dosya yükleyin. Farkı ERP kaydeder.
4. O gün hâlâ açık olan siparişleri ve bakiyeleri girin.
5. Bundan sonra hareketleri yalnızca ERP'ye girin.

Geçiş gününü, açılış bakiyelerini ve eski sistemin hâlâ bildirmesi gerekenleri mali müşavirinizle kararlaştırın.

## Yedek

ERP kendiliğinden yedek almaz. Her büyük yüklemeden önce, `compose.yaml` dosyasının olduğu klasörde yedek alın:

```
docker compose exec -T db pg_dump -U erp -Fc erp > backup.dump
```

Windows'ta bunun için PowerShell değil, Komut İstemi (`cmd`) kullanın.

Yedeğe dönmek için (**yedekten sonra girilen her şey silinir**):

```
docker compose stop erp
docker compose exec -T db pg_restore -U erp --clean --if-exists -d erp < backup.dump
docker compose start erp
```

Bu dosyada bütün firma verileriniz vardır. Güvenli bir yerde saklayın.

## Sık karşılaşılan sorunlar

**`1.250` kullanılabilir bir sayı değil**
Hücre metindir ve 1250 de 1,25 de olabilir. Sütunu Excel'de sayı olarak biçimlendirip değerleri düzeltin.

**Excel bu metni tarihe çevirmiş**
`1-2` gibi bir kod 1 Şubat olmuştur. Sütunu Metin olarak biçimlendirip kodu yeniden yazın.

**Bu kod ne dosyada ne de ERP'de var**
Bir ürün ağacı, fiyat veya stok satırındaki kod, Parçalar veya Tedarikçiler sayfasında yoktur. Çoğunlukla yazım hatası veya baştaki eksik sıfırdır.

**Bu ürünün stok hareketi var, birimi değiştirilemez**
Stok ve ürün ağaçları eski birimle yazılmıştır. Bunun yerine yeni kodla bir parça açın.

**Bu para birimi için kur yok**
Kuru **Kayıtlar > Kurlar ve saat ücretleri** bölümüne girin, sonra dosyayı yeniden seçin.
