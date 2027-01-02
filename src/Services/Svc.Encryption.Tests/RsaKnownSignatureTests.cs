using DKNet.Svc.Encryption.Ciphers;
using Shouldly;

namespace Svc.Encryption.Tests;

/// <summary>
///     Pins the RSA signature produced today (SHA256 + PKCS#1 v1.5 padding) so a padding or hash change turns red.
///     The key, data and signature are literals generated once from <see cref="RsaEncryption.Sign" /> on c445d18;
///     the key is a throwaway test key used nowhere else.
/// </summary>
public class RsaKnownSignatureTests
{
    #region Fields

    private const string Data = "DKNet RSA known-signature baseline";

    private const string PrivateKeyPkcs1Base64 =
        "MIIEowIBAAKCAQEAs2BBPt5P0F2/nN9jxI71WIx2EkK1G1SGcO6OiaMToyOx8itJCpuldkADqLP/"
        + "yut+PfjSsgrtYQsagIrDvvu8TpzqE2vIm3O2RfX8A/BQ1xe8+xYyhRtTASiBz1hONi6Mr1h/NwLN"
        + "h3cZ6ukdygvft9ZLe6nGyDYmTe+esqInrokcKwsNNllamR+Ggr9F6S0bLzMyApZOygAIBGf8KA94"
        + "wQxf9krpS5hTb5Pv85mzYk55YpSdiikqfblfWdQeRzvulv4zT+s+rwFb3jbqQ+ddXKYbSSiXBkPo"
        + "Fb5c5c7J1f4hQuqbAjaFGLyJQlwQTidYpljUfrugqzleHr1KCrGThQIDAQABAoIBABkpUl2oP5fh"
        + "3qP5rfv/dajzIwjStKbdx3IF9JaX+oQy2J44tik3xhD9T8YVYbcsK2w0ABIbeErZjOElFeovU63P"
        + "UwJgZyZvJ81OgQhoaF6TpN2vsmx7dbw+216ja20sQG3EQywLR5tN+KO8CYKzAbG+7J2vJgQlnF/o"
        + "UeGK33ga5TrvQk+Yx5jtf6xkwvqllhudvVh4F8Y4ESdG1T0tqmsztMbxfTopdaubkpZNpIg4uhkS"
        + "r8AkzOn0oy6nA0tRuFJAWo6Y4ptq0WwR5qKAvrUJQNyF0nvb8qcIkrl5mXKqfAaqrxD77L+FQcbW"
        + "IJKmgV0WPIX9yxrKakm7NKqCuuECgYEA5/RwDYHHBhdYe0aXwyuxRF6PG2ACH+f07bbvVADDenph"
        + "tLVqP+xcPilLlKmT8+k3OVmHXkjTrCGWBBn+Y8CpOHno5RKtaegCJ7+/5mB73O9Une2uffbH2oq5"
        + "wxNfyVSxIOmyyQzeLvWmnMNdh7Higcwa8MN8Ec8ae3aTsqXEE8kCgYEAxfh+DwZ+6kcZwuspj59A"
        + "8u9je9qmqr0tkTqQOqhfIrQ24W0XddYfmZpYx/PiahG26uJLWfcpTGF/TecGRJVNzKSRu4qIgwmD"
        + "Ht/pMn5S4PrImGc8wAqnrOK7CPyrPN7emHI0g4WYHTuQMWM7s+QrG6WJuoLZRbd1iz1+YBHSB90C"
        + "gYB+rpi4N8XMBNoVUeO2+1jwfzhnehMO++9gGQYy+cvJS6erO12RFfT3GjSmN8uPbjL0BnqROvMo"
        + "UpuNF+lA78s8BhD1czL04Xqz3Nzg5JchfjDXpCUltK9II3X7Hcy1t6SZ1ikH9xgty4o4mdauMrAD"
        + "tcaM8icDzvmmrodSDYi+SQKBgGbre+Wl099KHXt3NEElYuepSof+MT18Yi8pSggktmjdVda2F0c8"
        + "jWsWkedJxECuevD7un7H/uFlooBGhbyr/ilQuS7No5C0JkWr1JlakQ3DcvvAWBXitC8uJFxUt1VK"
        + "7GBGp0Rk9KLl712toEEycrLJyaN8GSakbOh5jLS3LwDFAoGBAMTb81Y/6MhiWERqWPbNVKc5u7S6"
        + "Es6YCycMnCI86MV2WdISX+3ESwzJhleM14aZR4YO3rv3frpgKpJT7jyTFngWyaoxP07o3b/gbLN5"
        + "LX1EG5kaRBm1NjT0jbDzneGCHjob9XAYyWDLopLDUvreLjkFy+7ccZ4E+NK7rQqP9AwZ";

    private const string PublicKeyPkcs1Base64 =
        "MIIBCgKCAQEAs2BBPt5P0F2/nN9jxI71WIx2EkK1G1SGcO6OiaMToyOx8itJCpuldkADqLP/yut+"
        + "PfjSsgrtYQsagIrDvvu8TpzqE2vIm3O2RfX8A/BQ1xe8+xYyhRtTASiBz1hONi6Mr1h/NwLNh3cZ"
        + "6ukdygvft9ZLe6nGyDYmTe+esqInrokcKwsNNllamR+Ggr9F6S0bLzMyApZOygAIBGf8KA94wQxf"
        + "9krpS5hTb5Pv85mzYk55YpSdiikqfblfWdQeRzvulv4zT+s+rwFb3jbqQ+ddXKYbSSiXBkPoFb5c"
        + "5c7J1f4hQuqbAjaFGLyJQlwQTidYpljUfrugqzleHr1KCrGThQIDAQAB";

    private const string ExpectedSignatureBase64 =
        "R8kDaPyAQiv2jhmlqtLcwkCLWiMmfsNkGqv0kh8/CnyiqLNPD4IHCbmO8nl3DrEDHE6vVpzukdNZ"
        + "MIvJrzvPu42Sagt9fOSPHzUxWHGUMSZ6g/K/uTJ+kPnp8YVjoYa9Nblp49kVyFO8Cxac1LS2MIsZ"
        + "BXnCGFp7p4PB1OPZRg1iuPxhtV2AXF58D0l5nRHNcDG33haDHBATAAhOssBpset9eEs70gnql/uY"
        + "YtEyO3x+21YAHBuh4ZOowJzhBi7HCoETUreTXTfWSRymnS/RA0NGfg3ReLroIZjrhtfrjK3oQIoy"
        + "LvQUoixjBrKMS9DsGfDVG+dihEBV9fVrGuxGOQ==";

    #endregion

    #region Methods

    [Fact]
    public void Sign_WithKnownKeyAndData_ReturnsKnownSignature()
    {
        using var rsa = new RsaEncryption(PrivateKeyPkcs1Base64);

        rsa.Sign(Data).ShouldBe(ExpectedSignatureBase64);
    }

    [Fact]
    public void Verify_WithPublicKeyOnly_AcceptsKnownSignature()
    {
        using var rsa = RsaEncryption.FromPublicKey(PublicKeyPkcs1Base64);

        rsa.Verify(Data, ExpectedSignatureBase64).ShouldBeTrue();
    }

    #endregion
}
