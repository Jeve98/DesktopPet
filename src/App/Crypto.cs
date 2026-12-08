using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace DesktopPet
{
    /// <summary>
    /// 에셋 묶음을 암호화한다. 목적은 "일반적인 방법(리소스 추출기, 압축 해제, strings 등)으로는
    /// 그림을 꺼낼 수 없게" 하는 것이다. 디버거로 메모리를 뜯는 수준은 막지 않는다(프로그램이
    /// 화면에 그림을 띄우는 이상 어딘가에선 복호화되므로 원리상 불가능).
    /// 키는 프로그램 안에 상수로 두므로 '난독화' 수준의 보호다.
    /// </summary>
    internal static class Crypto
    {
        // 이 값들을 바꾸면 기존에 내보낸 배포용 exe 의 팩은 못 읽는다(새로 내보내면 됨).
        const string Pass = "DesktopPet/pack/v1/0b4e-7a91-c2d6";
        static readonly byte[] Salt = { 0x44, 0x50, 0x65, 0x74, 0x9A, 0x13, 0x5C, 0xE7, 0x20, 0xF1, 0x6B, 0x8D, 0x31, 0xA4, 0x77, 0x02 };

        static byte[] DeriveKey()
        {
            using (Rfc2898DeriveBytes k = new Rfc2898DeriveBytes(Pass, Salt, 20000))
                return k.GetBytes(32);
        }

        /// <summary>plain → [IV 16바이트][AES-CBC 암호문].</summary>
        public static byte[] Encrypt(byte[] plain)
        {
            using (Aes aes = Aes.Create())
            {
                aes.KeySize = 256;
                aes.Key = DeriveKey();
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.GenerateIV();
                using (MemoryStream ms = new MemoryStream())
                {
                    ms.Write(aes.IV, 0, aes.IV.Length);
                    using (ICryptoTransform enc = aes.CreateEncryptor())
                    using (CryptoStream cs = new CryptoStream(ms, enc, CryptoStreamMode.Write))
                    {
                        cs.Write(plain, 0, plain.Length);
                        cs.FlushFinalBlock();
                    }
                    return ms.ToArray();
                }
            }
        }

        public static byte[] Decrypt(byte[] data)
        {
            if (data == null || data.Length <= 16) throw new InvalidDataException("암호문이 너무 짧습니다.");
            using (Aes aes = Aes.Create())
            {
                aes.KeySize = 256;
                aes.Key = DeriveKey();
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                byte[] iv = new byte[16];
                Array.Copy(data, 0, iv, 0, 16);
                aes.IV = iv;
                using (ICryptoTransform dec = aes.CreateDecryptor())
                using (MemoryStream ms = new MemoryStream(data, 16, data.Length - 16))
                using (CryptoStream cs = new CryptoStream(ms, dec, CryptoStreamMode.Read))
                using (MemoryStream outMs = new MemoryStream())
                {
                    byte[] buf = new byte[8192];
                    int n;
                    while ((n = cs.Read(buf, 0, buf.Length)) > 0) outMs.Write(buf, 0, n);
                    return outMs.ToArray();
                }
            }
        }
    }
}
