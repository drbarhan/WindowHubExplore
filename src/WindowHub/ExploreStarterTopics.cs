// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;

namespace WindowHub;

// Four cards per screen. Each local subject has five ready-to-send, distinct,
// age-appropriate questions. Native Windows emoji are used only when the
// Segoe Fluent Icons font has no recognizable subject-specific symbol.
internal sealed record ExploreStarterTopic(
    string Label, string Glyph, bool Blue, bool Emoji, string[] Questions);

internal static class ExploreStarterTopics
{
    internal static readonly ExploreStarterTopic[] All =
    [
        new("Bilim ve doğa", "\uE8BE", true, false, [
            "Bilim insanları doğayı araştırırken nasıl sorular sorar?",
            "Bir tohum nasıl büyüyüp kocaman bir bitkiye dönüşür?",
            "Doğadaki canlılar birbirine nasıl yardım eder?",
            "Bilimsel bir deneyi güvenli şekilde nasıl planlarız?",
            "Doğada gördüğümüz desenler neden birbirine benzer?"
        ]),
        new("Uzay", "🚀", false, true, [
            "Uzaya giden bir roket nasıl çalışır?",
            "Astronotlar uzayda nasıl yemek yer ve uyur?",
            "Uzay neden karanlık görünür?",
            "Dünya'nın dışına çıktığımızda yerçekimi nasıl değişir?",
            "Uzayı keşfetmek için hangi araçları kullanıyoruz?"
        ]),
        new("Dünyamız", "\uE774", false, false, [
            "Dünya neden yuvarlağa yakın bir şekildedir?",
            "Dünya kendi etrafında dönünce ne olur?",
            "Kıtalar milyonlarca yılda nasıl hareket eder?",
            "Dünya'nın içinde hangi katmanlar vardır?",
            "Dünya'yı yaşanabilir yapan özellikler nelerdir?"
        ]),
        new("Tarih ve kültür", "\uE81C", true, false, [
            "Geçmişte yaşayan insanların günlük hayatını nasıl öğreniyoruz?",
            "Farklı kültürlerin bayramları neden çeşitlidir?",
            "Tarihçiler eski mektuplardan neler anlar?",
            "İnsanlar eskiden nasıl haberleşirdi?",
            "Bir müze eski eşyaları neden korur?"
        ]),
        new("Dinozorlar", "🦖", true, true, [
            "Dinozorlar hangi dönemlerde yaşadı?",
            "Uzun boyunlu dinozorlar nasıl beslenirdi?",
            "Dinozorların yumurtaları hakkında neler biliyoruz?",
            "Fosiller sayesinde dinozorları nasıl tanıyoruz?",
            "Kuşların dinozorlarla nasıl bir akrabalığı var?"
        ]),
        new("Okyanuslar", "🌊", false, true, [
            "Okyanuslar neden tuzludur?",
            "Denizlerin en derin yerlerinde neler bulunur?",
            "Okyanus akıntıları Dünya'yı nasıl etkiler?",
            "Dalgalar nasıl oluşur?",
            "Okyanusları temiz tutmak için neler yapabiliriz?"
        ]),
        new("İnsan vücudu", "\uE716", false, false, [
            "Kalbimiz kanı vücudumuza nasıl pompalar?",
            "Kaslarımız hareket ederken nasıl çalışır?",
            "Neden uyumaya ihtiyacımız var?",
            "Vücudumuz mikroplara karşı kendini nasıl korur?",
            "Kemiklerimiz nasıl büyür ve güçlenir?"
        ]),
        new("İcatlar", "\uEA80", true, false, [
            "Ampulün icadı insanların hayatını nasıl değiştirdi?",
            "Tekerlek ilk kez ne amaçla kullanılmış olabilir?",
            "Bir mucit yeni bir fikrini nasıl dener?",
            "Telefonlar yıllar içinde nasıl gelişti?",
            "Günlük hayatta fark etmediğimiz hangi icatlar var?"
        ]),
        new("Gezegenler", "🪐", true, true, [
            "Güneş Sistemi'nde hangi gezegenler var?",
            "Satürn'ün halkaları nelerden oluşur?",
            "Mars neden kızıl görünür?",
            "Dünya ile Venüs arasındaki farklar nelerdir?",
            "Gezegenler Güneş'in etrafında nasıl döner?"
        ]),
        new("Hayvanlar", "🐾", false, true, [
            "Hayvanlar birbirleriyle nasıl iletişim kurar?",
            "Kış uykusuna yatan hayvanlar bunu neden yapar?",
            "Bazı hayvanlar kendilerini nasıl kamufle eder?",
            "Göç eden kuşlar yollarını nasıl bulur?",
            "Gece aktif olan hayvanların özellikleri nelerdir?"
        ]),
        new("Eski uygarlıklar", "\uE81C", false, false, [
            "Eski Mısırlılar piramitleri neden yaptı?",
            "Mezopotamya'da şehirler nasıl gelişti?",
            "Antik Roma'da çocuklar nasıl yaşardı?",
            "Mayalar takvimlerini nasıl kullanırdı?",
            "Eski uygarlıklarda yazı nasıl ortaya çıktı?"
        ]),
        new("Doğa olayları", "\uE753", true, false, [
            "Gökkuşağı nasıl oluşur?",
            "Deprem neden meydana gelir?",
            "Şimşek ve gök gürültüsü nasıl oluşur?",
            "Kar taneleri neden farklı şekillere sahiptir?",
            "Gelgit olayı denizleri nasıl değiştirir?"
        ]),
        new("Robotlar", "\uE99A", true, false, [
            "Robotlar çevrelerini nasıl algılar?",
            "Fabrikalarda robotlar hangi işleri yapar?",
            "Bir robotun hareket etmesi için neler gerekir?",
            "Robotlar insanlara hastanelerde nasıl yardımcı olabilir?",
            "Evde kullanabileceğimiz basit bir robot nasıl tasarlanır?"
        ]),
        new("Bitkiler", "\uE8BE", false, false, [
            "Bitkiler güneş ışığından nasıl yararlanır?",
            "Çiçekler neden farklı renklerde açar?",
            "Ağaçlar suyu köklerinden yapraklarına nasıl taşır?",
            "Bazı bitkiler neden dikenlidir?",
            "Tohumlar rüzgârla nasıl yayılır?"
        ]),
        new("Dünya ülkeleri", "\uE909", false, false, [
            "Dünya'da farklı ülkelerin dilleri neden farklıdır?",
            "Japonya'da çocukların okul hayatı nasıldır?",
            "Çölleri ve yağmur ormanları olan ülkeler hangileridir?",
            "Ülkelerin bayraklarındaki semboller ne anlatır?",
            "Farklı ülkelerde kahvaltıda neler yenir?"
        ]),
        new("Müzik", "\uE90B", true, false, [
            "Müzik aletleri farklı sesleri nasıl çıkarır?",
            "Bildiğimiz en eski müzik aletleri nelerdir?",
            "Bir orkestrada müzisyenler birlikte nasıl çalar?",
            "Müzik notaları nasıl ortaya çıktı?",
            "Dünyanın farklı ülkelerinde nasıl müzikler yapılır?"
        ]),
        new("Yıldızlar", "\uE734", true, false, [
            "Yıldızlar nasıl doğar?",
            "Yıldızların renkleri neden farklıdır?",
            "Gece gökyüzünde takımyıldızlarını nasıl buluruz?",
            "Güneş neden bir yıldızdır?",
            "Bazı yıldızlar neden gözümüze daha parlak görünür?"
        ]),
        new("Böcekler", "🐞", false, true, [
            "Karıncalar birlikte nasıl çalışır?",
            "Kelebekler nasıl başkalaşım geçirir?",
            "Arılar çiçeklere nasıl yardım eder?",
            "Böceklerin altı bacağı olmasının ne gibi faydası var?",
            "Ateş böcekleri nasıl ışık üretir?"
        ]),
        new("Arkeoloji", "🏺", false, true, [
            "Arkeologlar kazı yaparken nelere dikkat eder?",
            "Bulunan çömlek parçaları bize ne anlatır?",
            "Eski şehirlerin yerini nasıl keşfederiz?",
            "Bir buluntunun yaklaşık yaşı nasıl anlaşılır?",
            "Arkeolojik eserleri neden korumalıyız?"
        ]),
        new("Hava durumu", "\uE753", true, false, [
            "Hava durumu tahminleri nasıl hazırlanır?",
            "Bulutlar nasıl oluşur?",
            "Rüzgâr neden eser?",
            "Sıcak ve soğuk hava nasıl hareket eder?",
            "Yağmur ve kar arasındaki fark nedir?"
        ]),
        new("Deniz canlıları", "🐠", true, true, [
            "Balıklar suyun altında nasıl nefes alır?",
            "Ahtapotlar renklerini neden değiştirir?",
            "Mercan resiflerinde hangi canlılar yaşar?",
            "Deniz kaplumbağaları yollarını nasıl bulur?",
            "Balinalar birbirleriyle nasıl iletişim kurar?"
        ]),
        new("Yanardağlar", "🌋", false, true, [
            "Yanardağların içinden lav nasıl çıkar?",
            "Magma ile lav arasındaki fark nedir?",
            "Yanardağlar yeni adalar oluşturabilir mi?",
            "Bilim insanları yanardağları nasıl izler?",
            "Sönmüş bir yanardağ nasıl görünür?"
        ]),
        new("Güneş ve Ay", "🌙", false, true, [
            "Ay'ın şekli geceden geceye neden değişiyor?",
            "Güneş ışığı Dünya'ya nasıl ulaşır?",
            "Ay tutulması nasıl oluşur?",
            "Ay'da neden hava yok denecek kadar az?",
            "Güneş tutulması neden her ay yaşanmaz?"
        ]),
        new("Matematik", "\uE8EF", true, false, [
            "Sayıları ilk kullanan insanlar nasıl hesap yapıyordu?",
            "Doğada hangi geometrik şekilleri görebiliriz?",
            "Kesirleri bir pizzayla nasıl açıklayabiliriz?",
            "Bir problemi çözmenin birden fazla yolu olabilir mi?",
            "Sonsuzluk ne demektir?"
        ]),
        new("Sanat", "\uE790", true, false, [
            "Ressamlar renkleri karıştırınca neler olur?",
            "Mağara resimleri bize neler anlatır?",
            "Bir heykel hangi malzemelerden yapılabilir?",
            "Mozaik sanatında resimler nasıl oluşturulur?",
            "Farklı kültürlerde sanatın biçimleri neden değişir?"
        ]),
        new("Uzay araçları", "🛰️", false, true, [
            "Yapay uydular Dünya'nın çevresinde nasıl kalır?",
            "Bir uzay sondası başka gezegene nasıl gider?",
            "Uzay istasyonunda astronotlar neler yapar?",
            "Roket parçaları kalkıştan sonra neden ayrılır?",
            "Bir uzay aracını uzaktan nasıl yönetiriz?"
        ]),
        new("Ulaşım", "\uE7C0", false, false, [
            "Trenler rayların üzerinde nasıl ilerler?",
            "İlk bisikletler neye benziyordu?",
            "Uçaklar havada nasıl kalır?",
            "Elektrikli arabalar nasıl hareket eder?",
            "Gemiler ağır olmalarına rağmen neden batmaz?"
        ]),
        new("Bilgisayarlar", "\uE770", true, false, [
            "Bir bilgisayar bilgiyi nasıl saklar?",
            "İlk bilgisayarlar ne kadar büyüktü?",
            "Bilgisayar oyunları ekranda nasıl hareket oluşturur?",
            "İnternet sayesinde bilgisayarlar nasıl haberleşir?",
            "Bir programcı bilgisayara ne yapacağını nasıl anlatır?"
        ]),
        new("Elektrik", "\uE781", true, false, [
            "Elektrik devresi nasıl çalışır?",
            "Pil bir lambayı nasıl yakar?",
            "Şimşekte elektrik nasıl oluşur?",
            "Elektriği güvenli kullanmak neden önemlidir?",
            "İletken ve yalıtkan malzemeler arasındaki fark nedir?"
        ]),
        new("İklim ve çevre", "\uE8BE", false, false, [
            "İklim ile günlük hava durumu arasındaki fark nedir?",
            "Ağaçlar şehirleri nasıl serinletir?",
            "Geri dönüşüm doğaya nasıl katkı sağlar?",
            "Buzullar neden önemlidir?",
            "Bir evde su tasarrufu için neler yapabiliriz?"
        ]),
        new("İnsan beyni", "🧠", false, true, [
            "Beynimiz yeni bilgileri nasıl öğrenir?",
            "Hatıralarımızı nasıl saklarız?",
            "Beynimiz rüya görürken neler yapar?",
            "Duyularımız beyinde nasıl birleşir?",
            "Alıştırma yapmak yeni becerileri neden geliştirir?"
        ]),
        new("Spor", "⚽", true, true, [
            "Spor yaparken kalbimiz neden daha hızlı atar?",
            "Futbolda takım çalışması neden önemlidir?",
            "Olimpiyat Oyunları nasıl başladı?",
            "Farklı sporların kuralları nasıl belirlenir?",
            "Isınma hareketleri spordan önce neden yapılır?"
        ]),
        new("Kitaplar ve hikâyeler", "\uE8C3", true, false, [
            "İlk kitaplar nasıl hazırlanıyordu?",
            "Bir yazar hikâyesinin kahramanını nasıl oluşturur?",
            "Kütüphaneler kitapları nasıl düzenler?",
            "Masallar farklı kültürlere nasıl yayılır?",
            "Bir hikâyenin giriş, gelişme ve sonuç bölümleri ne işe yarar?"
        ]),
        new("Yemek bilimi", "🍎", false, true, [
            "Ekmek pişerken hamurun içinde neler olur?",
            "Meyveler olgunlaşınca neden tatlanır?",
            "Buz neden suda yüzer?",
            "Yemeklerde farklı kokular nasıl oluşur?",
            "Mayalanma hangi yiyeceklerin yapılmasını sağlar?"
        ]),
        new("Diller", "\uE775", false, false, [
            "Dünyada neden bu kadar çok dil konuşuluyor?",
            "Yeni bir dil öğrenirken beynimiz nasıl çalışır?",
            "İşaret dilleri nasıl iletişim kurar?",
            "Aynı kelime farklı dillerde neden farklı söylenir?",
            "Alfabeler tarih boyunca nasıl değişti?"
        ]),
        new("Mimarlık", "\uE80F", true, false, [
            "Köprüler ağır yükleri nasıl taşır?",
            "Gökdelenler rüzgâra karşı nasıl dayanır?",
            "Eski taş yapılar neden hâlâ ayakta?",
            "Bir ev tasarlarken mimarlar nelere dikkat eder?",
            "Farklı iklimlerde evler neden farklı yapılır?"
        ]),
        new("Fotoğrafçılık", "\uE722", true, false, [
            "Fotoğraf makinesi bir görüntüyü nasıl kaydeder?",
            "İlk fotoğraflar nasıl çekiliyordu?",
            "Işık bir fotoğrafın görünümünü nasıl değiştirir?",
            "Yakın ve uzak görüntüler için lensler nasıl çalışır?",
            "Hareketli bir nesneyi net çekmek nasıl mümkün olur?"
        ]),
        new("Enerji kaynakları", "\uE781", false, false, [
            "Güneş panelleri elektrik nasıl üretir?",
            "Rüzgâr türbinleri nasıl çalışır?",
            "Hidroelektrik santraller suyun gücünden nasıl yararlanır?",
            "Yenilenebilir enerji ne anlama gelir?",
            "Evlerde enerjiyi daha verimli kullanmanın yolları nelerdir?"
        ]),
        new("Zaman ve takvim", "\uE787", false, false, [
            "Bir gün neden 24 saate bölünmüş?",
            "Aylar ve mevsimler takvimde nasıl yer alır?",
            "Güneş saatleri zamanı nasıl gösterir?",
            "Dünyanın farklı yerlerinde saat neden değişir?",
            "Artık yıl neden dört yılda bir gerçekleşir?"
        ]),
        new("Haritalar", "\uE81E", true, false, [
            "Haritalarda yönleri nasıl buluruz?",
            "Bir haritanın ölçeği ne işe yarar?",
            "Dağlar ve nehirler haritada nasıl gösterilir?",
            "Eskiden kâşifler yol bulmak için ne kullanırdı?",
            "Dijital haritalar konumumuzu nasıl belirler?"
        ])
    ];

    private static readonly Dictionary<string, int> NextIndexes = new(StringComparer.Ordinal);

    internal static string NextQuestion(ExploreStarterTopic topic)
    {
        // Five-question local cycle; persistence across app restarts is not required.
        var index = NextIndexes.GetValueOrDefault(topic.Label);
        NextIndexes[topic.Label] = (index + 1) % topic.Questions.Length;
        return topic.Questions[index];
    }
}
