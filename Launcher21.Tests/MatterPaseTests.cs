using System.Numerics;
using Launcher21.Models.Devices.Matter;

namespace Launcher21.Tests
{
    public class MatterPaseTests
    {
        [Fact]
        public void Generator_And_MN_AreOnCurve()
        {
            Assert.True(P256Point.G.IsOnCurve());
            Assert.True(MatterPase.M.IsOnCurve());
            Assert.True(MatterPase.N.IsOnCurve());
        }

        [Fact]
        public void Order_Times_G_IsInfinity()
        {
            Assert.True(P256Point.G.Multiply(P256Point.Order).IsInfinity);
        }

        [Fact]
        public void Multiply_KnownVector_2G()
        {
            var p = P256Point.G.Multiply(2);
            Assert.Equal("7CF27B188D034F7E8A52380304B51AC3C08969E277F21B35A60B48FC47669978",
                Convert.ToHexString(p.Encode().AsSpan(1, 32)));
            Assert.Equal("07775510DB8ED040293D9AC69F7430DBBA7DADE63CE982299E04B79D227873D1",
                Convert.ToHexString(p.Encode().AsSpan(33, 32)));
        }

        [Fact]
        public void Encode_Decode_RoundTrip()
        {
            var p = P256Point.G.Multiply(123456789);
            Assert.Equal(p, P256Point.Decode(p.Encode()));
        }

        [Fact]
        public void Pase_ProverAndVerifier_AgreeOnKeysAndConfirmations()
        {
            var salt = new byte[32];
            new Random(1).NextBytes(salt);
            var (w0, w1) = MatterPase.DeriveW(20202021, salt, 1000);
            var l = MatterPase.ComputeL(w1);
            var context = MatterPase.ComputeContext(new byte[] { 1, 2 }, new byte[] { 3, 4 });

            var x = MatterPase.RandomScalar();
            var y = MatterPase.RandomScalar();
            var shareX = MatterPase.ProverShare(x, w0);
            var shareY = MatterPase.VerifierShare(y, w0);

            var prover = MatterPase.FinishProver(x, w0, w1, shareX, shareY, context);
            var verifier = MatterPase.FinishVerifier(y, w0, l, shareX, shareY, context);

            Assert.Equal(prover.ConfirmationFromProver, verifier.ConfirmationFromProver);
            Assert.Equal(prover.ConfirmationFromVerifier, verifier.ConfirmationFromVerifier);
            Assert.Equal(prover.Keys.I2RKey, verifier.Keys.I2RKey);
            Assert.Equal(prover.Keys.R2IKey, verifier.Keys.R2IKey);
            Assert.Equal(prover.Keys.AttestationChallenge, verifier.Keys.AttestationChallenge);
        }

        [Fact]
        public void Pase_WrongPasscode_ProducesDifferentConfirmation()
        {
            var salt = new byte[16];
            var (w0, w1) = MatterPase.DeriveW(20202021, salt, 1000);
            var (w0Bad, w1Bad) = MatterPase.DeriveW(11111111, salt, 1000);
            var l = MatterPase.ComputeL(w1);
            var context = new byte[32];

            var x = MatterPase.RandomScalar();
            var y = MatterPase.RandomScalar();
            var shareX = MatterPase.ProverShare(x, w0Bad);
            var shareY = MatterPase.VerifierShare(y, w0);

            var prover = MatterPase.FinishProver(x, w0Bad, w1Bad, shareX, shareY, context);
            var verifier = MatterPase.FinishVerifier(y, w0, l, shareX, shareY, context);

            Assert.NotEqual(prover.ConfirmationFromVerifier, verifier.ConfirmationFromVerifier);
        }
    }
}
