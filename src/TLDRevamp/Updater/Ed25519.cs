using System.Numerics;
using System.Security.Cryptography;

namespace TLDRevamp.Updater
{
    /// Ed25519 signature check (verify only), from the RFC 8032 reference code. The game's Mono has no Ed25519, and the
    /// updater installs only what a maintainer signed (docs/plans/AUTO-UPDATE-PLAN.md). BigInteger arithmetic: slow next
    /// to a real library, but it runs a few times per game start. Shared with the preloader and tools/unit/UpdaterTest
    /// (the RFC 8032 vectors and changed signatures, keys and messages); tools/updatesign.py is the same code in Python.
    internal static class Ed25519
    {
        static readonly BigInteger P = BigInteger.Pow(2, 255) - 19;
        static readonly BigInteger Q = BigInteger.Pow(2, 252) + BigInteger.Parse("27742317777372353535851937790883648493");
        static readonly BigInteger D = Mod(-121665 * Inv(121666));
        static readonly BigInteger SqrtM1 = BigInteger.ModPow(2, (P - 1) / 4, P);
        static readonly BigInteger[] G = Base();

        static BigInteger Mod(BigInteger x) { var r = x % P; return r.Sign < 0 ? r + P : r; }
        static BigInteger Inv(BigInteger x) => BigInteger.ModPow(Mod(x), P - 2, P);

        static BigInteger[] Base()
        {
            var y = Mod(4 * Inv(5));
            var x = RecoverX(y, 0).Value;
            return new[] { x, y, BigInteger.One, Mod(x * y) };
        }

        static BigInteger[] Add(BigInteger[] a, BigInteger[] b)
        {
            var A = Mod((a[1] - a[0]) * (b[1] - b[0]));
            var B = Mod((a[1] + a[0]) * (b[1] + b[0]));
            var C = Mod(2 * a[3] * b[3] * D);
            var Dd = Mod(2 * a[2] * b[2]);
            BigInteger E = B - A, F = Dd - C, Gg = Dd + C, H = B + A;
            return new[] { Mod(E * F), Mod(Gg * H), Mod(F * Gg), Mod(E * H) };
        }

        static BigInteger[] Mul(BigInteger s, BigInteger[] p)
        {
            var q = new[] { BigInteger.Zero, BigInteger.One, BigInteger.One, BigInteger.Zero };
            while (s.Sign > 0)
            {
                if (!s.IsEven) q = Add(q, p);
                p = Add(p, p);
                s >>= 1;
            }
            return q;
        }

        static bool Equal(BigInteger[] a, BigInteger[] b) =>
            Mod(a[0] * b[2] - b[0] * a[2]).IsZero && Mod(a[1] * b[2] - b[1] * a[2]).IsZero;

        /// null when y is not the y of a curve point
        static BigInteger? RecoverX(BigInteger y, int sign)
        {
            if (y >= P) return null;
            var x2 = Mod((y * y - 1) * Inv(D * y * y + 1));
            if (x2.IsZero) return sign != 0 ? (BigInteger?)null : BigInteger.Zero;
            var x = BigInteger.ModPow(x2, (P + 3) / 8, P);
            if (!Mod(x * x - x2).IsZero) x = Mod(x * SqrtM1);
            if (!Mod(x * x - x2).IsZero) return null;
            if ((int)(x & 1) != sign) x = P - x;
            return x;
        }

        /// little-endian, unsigned
        static BigInteger Int(byte[] b, int offset, int count)
        {
            var le = new byte[count + 1];
            System.Array.Copy(b, offset, le, 0, count);
            return new BigInteger(le);
        }

        static BigInteger[] Decompress(byte[] s, int offset)
        {
            var y = Int(s, offset, 32);
            int sign = (int)(y >> 255);
            y &= (BigInteger.One << 255) - 1;
            var x = RecoverX(y, sign);
            return x == null ? null : new[] { x.Value, y, BigInteger.One, Mod(x.Value * y) };
        }

        static BigInteger HashModQ(byte[] r, byte[] a, byte[] msg)
        {
            using (var sha = SHA512.Create())
            {
                sha.TransformBlock(r, 0, 32, null, 0);
                sha.TransformBlock(a, 0, 32, null, 0);
                sha.TransformFinalBlock(msg, 0, msg.Length);
                return Int(sha.Hash, 0, 64) % Q;
            }
        }

        /// Is <paramref name="signature"/> (64 bytes) <paramref name="message"/> signed by the key <paramref name="publicKey"/> (32 bytes)?
        /// Malformed keys and signatures are simply not valid: this never throws for bad input.
        public static bool Verify(byte[] publicKey, byte[] message, byte[] signature)
        {
            if (publicKey == null || publicKey.Length != 32 || signature == null || signature.Length != 64 || message == null) return false;
            var A = Decompress(publicKey, 0);
            if (A == null) return false;
            var R = Decompress(signature, 0);
            if (R == null) return false;
            var s = Int(signature, 32, 32);
            if (s >= Q) return false;
            var rBytes = new byte[32];
            System.Array.Copy(signature, 0, rBytes, 0, 32);
            var h = HashModQ(rBytes, publicKey, message);
            return Equal(Mul(s, G), Add(R, Mul(h, A)));
        }

        /// Is this a 32-byte Ed25519 public key (a point on the curve)? A key typed wrong can't sign anything; this says so.
        public static bool ValidPublicKey(byte[] publicKey) => publicKey != null && publicKey.Length == 32 && Decompress(publicKey, 0) != null;

        /// Hex (64 or 128 digits) to bytes; null when it isn't hex of an even length.
        public static byte[] Hex(string hex)
        {
            hex = hex?.Trim();
            if (string.IsNullOrEmpty(hex) || hex.Length % 2 != 0) return null;
            var b = new byte[hex.Length / 2];
            for (int i = 0; i < b.Length; i++)
            {
                int hi = Digit(hex[2 * i]), lo = Digit(hex[2 * i + 1]);
                if (hi < 0 || lo < 0) return null;
                b[i] = (byte)(hi * 16 + lo);
            }
            return b;
        }

        static int Digit(char c) => c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;
    }
}
