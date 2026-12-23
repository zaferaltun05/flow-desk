<p align="center"><img src="assets/logo.svg" width="88" alt=""></p>
<h1 align="center">FlowDesk</h1>
<p align="center">Ne yapacağını, yapmadan önce gösteren Windows otomasyon stüdyosu.</p>
<p align="center"><a href="README.md">English</a> · <a href="docs/USER_GUIDE.md">Kullanım kılavuzu (İngilizce)</a></p>

![Deneme çalıştırması](docs/screenshots/editor-light-tr.png)

## Neden

İndirilenleri düzenlemek, bir raporu arşivlemek, bir sitenin açılıp açılmadığına bakmak: her gün tekrarlanan küçük işler. Bulut hizmetleri hesap ve verinizi ister, betikler ise programlama bilgisi. Bir dosya taşınmadan önce asıl önemli soruyu ise çok az araç yanıtlar: *tam olarak ne olacak?*

FlowDesk bilgisayarınızda çalışır. Adımları bir çizim üzerinde bağlarsınız. **Deneme çalıştırması** hiçbir şeye dokunmadan bütün işlemleri listeler. Dosya değiştiren, program açan veya veri gönderen akış, ancak **içeriğini onayladıktan** sonra çalışır; değişirse yeniden sorar.

## Özellikler

- Geri alma, çoklu seçim, yakınlaştırma ve tam klavye desteği olan **sürükle-bırak editör**
- **31 adım türü**: dosya ve klasör, HTTP isteği, indirme, JSON, program, PowerShell / CMD / Python, klavye ve fare, pano, bildirim
- **Koşul, döngü, değişken** ve başka akışları çağıran akışlar
- **Otomatik başlatma**: belirli aralıkla, her gün, haftanın günlerinde veya dosya geldiğinde
- **Hata yönetimi**: artan beklemeyle yeniden deneme, süre sınırı, ayrı hata dalı
- **Hata ayıklama**: durma noktası, adım adım çalıştırma, canlı değerler
- Yerel SQLite dosyasında **işlem geçmişi**
- Okunabilir JSON ile **içe ve dışa aktarma**; içe aktarılan akışa kendiliğinden güvenilmez
- Türkçe ve İngilizce, koyu ve açık tema

## Kurulum

Windows 10 (1809) veya 11 x64 ile WebView2 Runtime gerekir (güncel Windows'ta vardır). ZIP dosyasını [sürümler sayfasından](https://github.com/zaferaltun05/flow-desk/releases) indirin, `SHA256SUMS.txt` ile karşılaştırın, açın ve `FlowDesk.exe` dosyasını başlatın. Paketi kendiniz de derleyebilirsiniz:

```powershell
./build.ps1          # testler, ardından releases/<sürüm>/ altında zip
```

Program imzalı olmadığı için SmartScreen uyarı gösterebilir.

## Geliştirme

```powershell
dotnet test
dotnet run --project src/FlowDesk.App
node tests/ui/smoke.mjs      # gerçek pencereyi kullanan deneme (Node 22+)
```

## Güvenlik ve gizlilik

Hesap ve telemetri yok. Ağ yalnızca sizin akışınızdaki HTTP adımları çalışınca kullanılır. Ayrıntılar: [SECURITY](SECURITY.md), [PRIVACY](docs/PRIVACY.md), [bilinen sınırlamalar](docs/KNOWN_LIMITATIONS.md).

## Nasıl geliştirildi?

FlowDesk, insan yönlendirmesiyle yapay zekâ kodlama ajanları (Claude Code ve Antigravity) kullanılarak geliştirildi. Kodu, yazmayan bir ajan ayrıca denetledi; bkz. [docs/REVIEW.md](docs/REVIEW.md).

## Lisans

[MIT](LICENSE)
