# WindowHub Explore

**Explore together, learn together.**

Windows 11 x64 · Free & Open Source · MPL-2.0

[**Download the Latest Release**](https://github.com/drbarhan/WindowHubExplore/releases/latest)

[English](#english) · [Türkçe](#türkçe) · [Slovenščina](#slovenščina)

## Screenshots

Screenshots show the earlier v0.1.28 preview. · Görseller önceki v0.1.28 önizleme sürümüne aittir. · Posnetki prikazujejo prejšnjo predogledno različico v0.1.28.

| Explore new topics | Connect with ChatGPT |
| --- | --- |
| ![English exploration home screen](screenshots/home-en.webp) | ![ChatGPT connection screen](screenshots/connection-en.webp) |
| **Interactive research** | **Research in Turkish** |
| ![English research screen](screenshots/research-en.webp) | ![Turkish research screen](screenshots/research-tr.webp) |
| **Dark mode · Slovenian** | **Explore in Slovenian** |
| ![Slovenian research screen in dark mode](screenshots/research-sl-dark.webp) | ![Slovenian exploration home screen](screenshots/home-sl.webp) |

---

## English

WindowHub Explore is a free, open-source Windows application designed to encourage curiosity, exploration and learning, especially among young people.

It provides a dedicated research environment connected to an existing ChatGPT account without accessing or displaying the account's existing conversation history. Research history is stored separately on the user's computer, while the application is designed to make efficient use of the existing ChatGPT plan.

### Features

- Connect with your existing ChatGPT account.
- Explore suggested topics and ask your own questions.
- Discover new information through interactive conversations.
- Keep your research history locally on your computer.
- Light, dark and system theme options.
- English, Turkish and Slovenian language support.
- No developer telemetry or advertising.

### Getting started

1. Download the latest release.
2. Extract the downloaded ZIP file and run WindowHubExplore.exe.

**Initial release v1.0.0:** The executable is unsigned. Windows SmartScreen may display a warning or block execution.
3. Review the terms and privacy notice.
4. Connect your ChatGPT account and start exploring.

**Requirements:** Windows 11 x64, an eligible ChatGPT account and an internet connection.

The application uses your existing ChatGPT plan, subject to its applicable usage limits. Younger users must meet the applicable age and account requirements.

[Privacy Notice](./PRIVACY.md) · [Terms of Use](./TERMS.md)

---

## Türkçe

**Birlikte keşfet, birlikte öğren.**

WindowHub Explore, özellikle gençlerin merakını, araştırma isteğini ve öğrenme alışkanlıklarını desteklemek için geliştirilmiş ücretsiz, açık kaynaklı bir Windows uygulamasıdır.

Mevcut ChatGPT hesabının sohbet geçmişine erişmeden veya bu geçmişi görüntülemeden bağımsız bir araştırma ortamı sunar. Araştırma geçmişi kullanıcının bilgisayarında ayrı olarak saklanırken mevcut ChatGPT planının verimli kullanılması hedeflenir.

### Özellikler

- Mevcut ChatGPT hesabıyla bağlantı.
- Önerilen konular ve kendi sorularınızla araştırma.
- Etkileşimli sohbetlerle yeni bilgiler keşfetme.
- Bilgisayarınızda saklanan yerel araştırma geçmişi.
- Açık, koyu ve sistem teması seçenekleri.
- İngilizce, Türkçe ve Slovence dil desteği.
- Geliştirici telemetrisi ve reklam içermez.

### Başlangıç

1. En güncel sürümü indirin.
2. ZIP dosyasını açarak WindowHubExplore.exe uygulamasını çalıştırın.

**İlk yayın v1.0.0:** EXE dijital olarak imzalanmamıştır. Windows SmartScreen uyarı gösterebilir veya çalıştırmayı engelleyebilir.
3. Kullanım koşullarını ve gizlilik bildirimini inceleyin.
4. ChatGPT hesabınızı bağlayarak keşfetmeye başlayın.

**Gereksinimler:** Windows 11 x64, uygun bir ChatGPT hesabı ve internet bağlantısı.

Uygulama, mevcut ChatGPT planınızı geçerli kullanım sınırları dahilinde kullanır. Genç kullanıcılar geçerli yaş ve hesap koşullarını karşılamalıdır.

[En Güncel Sürümü İndir](https://github.com/drbarhan/WindowHubExplore/releases/latest)

[Gizlilik Bildirimi](./PRIVACY.tr.md) · [Kullanım Koşulları](./TERMS.tr.md)

---

## Slovenščina

**Raziskujmo skupaj, učimo se skupaj.**

WindowHub Explore je brezplačna, odprtokodna aplikacija za Windows, zasnovana za spodbujanje radovednosti, raziskovanja in učenja, predvsem med mladimi.

Z obstoječim računom ChatGPT omogoča samostojno raziskovalno okolje brez dostopa do obstoječe zgodovine pogovorov ali njenega prikazovanja. Zgodovina raziskovanja se ločeno shranjuje na uporabnikovem računalniku, aplikacija pa je zasnovana za učinkovito uporabo obstoječega paketa ChatGPT.

### Funkcije

- Povezava z obstoječim računom ChatGPT.
- Raziskovanje predlaganih tem in zastavljanje lastnih vprašanj.
- Odkrivanje novih informacij z interaktivnimi pogovori.
- Lokalno shranjevanje zgodovine raziskovanja.
- Svetla, temna in sistemska tema.
- Podpora za angleščino, turščino in slovenščino.
- Brez telemetrije razvijalca in oglasov.

### Začetek uporabe

1. Prenesite najnovejšo različico.
2. Razširite datoteko ZIP in zaženite WindowHubExplore.exe.

**Prva izdaja v1.0.0:** Izvršljiva datoteka ni digitalno podpisana. Windows SmartScreen lahko prikaže opozorilo ali prepreči zagon.
3. Preberite pogoje uporabe in obvestilo o zasebnosti.
4. Povežite svoj račun ChatGPT in začnite raziskovati.

**Zahteve:** Windows 11 x64, ustrezen račun ChatGPT in internetna povezava.

Aplikacija uporablja vaš obstoječi paket ChatGPT v okviru veljavnih omejitev uporabe. Mlajši uporabniki morajo izpolnjevati veljavne starostne pogoje in pogoje za uporabo računa.

[Prenesi najnovejšo različico](https://github.com/drbarhan/WindowHubExplore/releases/latest)

[Obvestilo o zasebnosti](./PRIVACY.sl.md) · [Pogoji uporabe](./TERMS.sl.md)

---

## Build from Source

Requirements: Windows 11 x64, .NET 10 SDK and compatible Windows desktop build tools.

Clone the repository and run the following command from its root directory:

```powershell
dotnet publish src/WindowHub/WindowHubExplore.csproj -c Release -r win-x64 --self-contained true -p:Platform=x64 -o publish
```

The generated application will be available in the publish directory.

## License

WindowHub Explore is licensed under the **Mozilla Public License 2.0**.

[License](./LICENSE) · [Third-Party Notices](./THIRD-PARTY-NOTICES.md)

## Support

[GitHub Issues](https://github.com/drbarhan/WindowHubExplore/issues) · [Security](https://github.com/drbarhan/WindowHubExplore/security)

Please do not share sensitive personal information in public issues.

---

**WindowHub Explore by Barhan**

Developed by [Barhan Pekel](https://github.com/drbarhan).

An independent application, not affiliated with OpenAI.
