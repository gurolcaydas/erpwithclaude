# Kurulum

ERP'yi kendi bilgisayarınızda denemek içindir. [English](install.md)

Yaklaşık 5 GB boş disk alanı ve ilk başlatma için internet bağlantısı gerekir.

## Mac

1. **Docker Desktop'ı kurun.** Mac'inizin çipine uygun olanı [indirin](https://docs.docker.com/desktop/setup/install/mac-install/) (Apple menüsü > Bu Mac Hakkında, Apple veya Intel yazar). Dosyayı açıp Docker'ı Uygulamalar klasörüne sürükleyin.
2. **Docker'ı açın** ve koşulları kabul edin. Çalıştığını yazana kadar bekleyin.
3. **ERP'yi indirin.** GitHub sayfasında **Code > Download ZIP** seçin. İndirilenler klasöründe .zip olarak kaldıysa çift tıklayın.
4. **Başlatın.** Terminal'i açın, `cd` ve bir boşluk yazın, açılan klasörü pencereye sürükleyip Enter'a basın. Sonra şunu çalıştırın:

   ```
   sh start.sh
   ```

   İlk başlatma birkaç dakika sürer. ERP hazır olunca tarayıcı kendiliğinden açılır.
5. `admin@demo.local` kullanıcısı ve `erp-test-2026` parolasıyla **giriş yapın**.

## Windows

1. **Docker Desktop'ı kurun.** [İndirin](https://docs.docker.com/desktop/setup/install/windows-install/) ve WSL 2 seçeneğini işaretli bırakın. Docker'ı açın, koşulları kabul edin ve çalıştığını yazana kadar bekleyin.
2. **ERP'yi indirin.** GitHub sayfasında **Code > Download ZIP** seçin, sonra dosyaya sağ tıklayıp **Tümünü ayıkla** deyin.
3. **Başlatın.** `compose.yaml` dosyasının olduğu klasörü açın, adres çubuğuna `cmd` yazıp Enter'a basın. Sonra şunları çalıştırın:

   ```
   copy .env.example .env
   docker compose up --build --detach
   ```

4. http://localhost:8080 adresini açın, `admin@demo.local` ve `erp-test-2026` ile giriş yapın. Sayfa açılmazsa yarım dakika bekleyip yenileyin.

## Linux

Compose eklentisiyle birlikte [Docker Engine](https://docs.docker.com/engine/install/) kurun, depoyu indirin ve klasöründe `sh start.sh` çalıştırın. Docker "permission denied" derse kullanıcınızın henüz Docker yetkisi olmayabilir: [Docker'ın kurulum sonrası adımlarına](https://docs.docker.com/engine/install/linux-postinstall/) bakın.

## Günlük kullanım

| | Mac ve Linux | Windows |
|---|---|---|
| Başlat | `sh start.sh` | `docker compose up --build --detach` |
| Durdur, veriler kalsın | `sh start.sh stop` | `docker compose stop` |
| Girilen her şeyi sil, örnek veriye dön | `sh start.sh reset` | `docker compose down -v` |
| Girilen her şeyi sil, [kendi verileriniz](veri-tasima.md) için boş başlat | `sh start.sh empty` | [Veri taşıma](veri-tasima.md#1-örnek-fabrika-olmadan-başlatın) sayfasına bakın |

**Güncelleme:** yeni ZIP'i indirip açın ve aynı şekilde başlatın. Docker verileri klasörün dışında tuttuğu için verileriniz kalır. `.env` dosyasını değiştirdiyseniz önce eskisini yeni klasöre kopyalayın. Bazı güncellemeler veritabanını geri alınamayacak biçimde değiştirir.

## Ayarlar

Ayarlar `.env` dosyasındadır. İlk başlatma bu dosyayı `.env.example` dosyasından oluşturur. Finder noktayla başlayan dosyaları gizler; görmek için Command+Shift+. tuşlarına basın.

| Ayar | Anlamı |
|---|---|
| `DEMO_PASSWORD` | Bütün örnek kullanıcıların parolası. Yalnızca örnek veri yüklenirken kullanılır, bu yüzden değiştirmek için sıfırlamak gerekir. |
| `START_WITH` | Örnek fabrika için `sample`, kendi verileriniz için `empty`. Yalnızca ilk başlatmada kullanılır, değiştirmek için sıfırlamak gerekir. |
| `DB_PASSWORD` | Veritabanının parolası. İlk başlatmada kaydedilir, değiştirmek için sıfırlamak gerekir. |
| `ERP_PORT` | `http://localhost:8080` adresindeki sayı |

ERP'yi yalnızca kendi bilgisayarınız açabilir. Bunu değiştirmeyin, çünkü bu kurulumda https yoktur.

## Bir sorun çıkarsa

**`command not found: docker`**
Docker kurulu değil veya hiç açılmamış. Uygulamalar'dan Docker'ı açın, çalıştığını yazana kadar bekleyin, Terminal'i kapatıp yenisini açın. Terminal Docker'ı bulamasa da `sh start.sh` bulur.

**`Cannot connect to the Docker daemon`**
Docker kurulu ama çalışmıyor. Açın ve çalıştığını yazana kadar bekleyin.

**`cannot open start.sh` veya `no configuration file provided`**
Terminal başka bir klasörde. `compose.yaml` dosyasının olduğu klasöre geçin. ZIP açıldıktan sonra bazen bir klasör daha içeridedir.

**`port is already allocated` veya `address already in use`**
8080'i başka bir program kullanıyor. `.env` dosyasına `ERP_PORT=8090` yazın, yeniden başlatın ve http://localhost:8090 adresini açın.

**`password authentication failed for user "erp"`**
Veritabanı başka bir `DB_PASSWORD` ile oluşturulmuş. `.env` dosyasına eskisini yazın veya verilere ihtiyacınız yoksa sıfırlayın.

**Giriş kabul edilmiyor**
Parola, ilk başlatmadaki `DEMO_PASSWORD` değeridir. Bilmiyorsanız sıfırlayın. Çok sayıda yanlış denemeden sonra bir dakika bekleyin.

**Başka bir sorun**
`docker compose logs --tail 50 erp` çalıştırın ve yazdığı satırlarla bir issue açın.

## Kaldırma

Sıfırlama komutunu çalıştırın, sonra klasörü silin. Docker Desktop diğer programlar gibi kaldırılır.
