using System.Security.Cryptography;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.Pkcs;
using Org.BouncyCastle.Asn1.Sec;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Asn1.X9;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Pkcs;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.Utilities;
using Org.BouncyCastle.X509;

namespace ThreeTView.Win7;

// Framework 4.8 lacks the SPKI and PKCS#8 convenience methods. Use the
// standard DER codecs for the app's named P-256 keys, and keep signing and
// verification in Windows CNG. Reject other algorithms and trailing data.
internal enum DSASignatureFormat { IeeeP1363FixedFieldConcatenation }

internal static class FrameworkKeys
{
    private static readonly DerObjectIdentifier Curve=SecObjectIdentifiers.SecP256r1;

    private static void Check(AlgorithmIdentifier header)
    {
        if (!X9ObjectIdentifiers.IdECPublicKey.Equals(header.Algorithm) || !Curve.Equals(header.Parameters))
            throw new CryptographicException("Expected a named P-256 key.");
    }

    private static ECParameters PublicParameters(ECPublicKeyParameters publicKey)
    {
        var point=publicKey.Q.Normalize();
        if (!Curve.Equals(publicKey.PublicKeyParamSet) || point.IsInfinity || !point.IsValid())
            throw new CryptographicException("Invalid P-256 public key.");
        return new ECParameters { Curve=ECCurve.NamedCurves.nistP256,
            Q=new ECPoint { X=point.AffineXCoord.GetEncoded(), Y=point.AffineYCoord.GetEncoded() } };
    }

    public static void ImportSubjectPublicKeyInfo(this ECDsa target, byte[] input, out int read)
    {
        try
        {
            var info=SubjectPublicKeyInfo.GetInstance(Asn1Object.FromByteArray(input));
            Check(info.Algorithm);
            var key=(ECPublicKeyParameters)PublicKeyFactory.CreateKey(info);
            target.ImportParameters(PublicParameters(key));
            read=input.Length;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new CryptographicException("Invalid public key.",ex);
        }
    }

    public static byte[] ExportSubjectPublicKeyInfo(this ECDsa source)
    {
        var value=source.ExportParameters(false);
        if (!ThreeTView.Endpoint.EndpointBootstrap.IsP256(source))throw new CryptographicException();
        var curve=ECNamedCurveTable.GetByOid(Curve).Curve;
        var point=curve.ValidatePoint(new Org.BouncyCastle.Math.BigInteger(1,value.Q.X),
            new Org.BouncyCastle.Math.BigInteger(1,value.Q.Y));
        return SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(
            new ECPublicKeyParameters("ECDSA",point,Curve)).GetDerEncoded();
    }

    public static byte[] ExportPkcs8PrivateKey(this ECDsa source)
    {
        var value=source.ExportParameters(true);
        try
        {
            if (!ThreeTView.Endpoint.EndpointBootstrap.IsP256(source))throw new CryptographicException();
            var key=new ECPrivateKeyParameters("ECDSA",new Org.BouncyCastle.Math.BigInteger(1,value.D),Curve);
            return PrivateKeyInfoFactory.CreatePrivateKeyInfo(key).GetDerEncoded();
        }
        finally { CryptographicOperations.ZeroMemory(value.D); }
    }

    public static void ImportPkcs8PrivateKey(this ECDsa target, byte[] input, out int read)
    {
        byte[]? d=null;
        try
        {
            var info=PrivateKeyInfo.GetInstance(Asn1Object.FromByteArray(input));
            Check(info.PrivateKeyAlgorithm);
            var key=(ECPrivateKeyParameters)PrivateKeyFactory.CreateKey(info);
            var encoded=ECPrivateKeyStructure.GetInstance(info.ParsePrivateKey()).PublicKey;
            if(encoded is null || !Curve.Equals(key.PublicKeyParamSet)) throw new CryptographicException();
            var point=key.Parameters.Curve.DecodePoint(encoded.GetOctets());
            var value=PublicParameters(new ECPublicKeyParameters("ECDSA",point,Curve));
            value.D=d=BigIntegers.AsUnsignedByteArray(32,key.D);
            target.ImportParameters(value);
            read=input.Length;
        }
        catch(Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new CryptographicException("Invalid private key.",ex);
        }
        finally { if(d!=null)CryptographicOperations.ZeroMemory(d); }
    }

    public static byte[] SignData(this ECDsa key, byte[] bytes, HashAlgorithmName algorithm, DSASignatureFormat format)
    {
        if(format!=DSASignatureFormat.IeeeP1363FixedFieldConcatenation || algorithm!=HashAlgorithmName.SHA256 || key.KeySize!=256)
            throw new CryptographicException();
        byte[] signature=key.SignData(bytes,algorithm);
        if(signature.Length!=64)throw new CryptographicException();
        return signature;
    }

    public static bool VerifyData(this ECDsa key, byte[] bytes, byte[] signature, HashAlgorithmName algorithm, DSASignatureFormat format) =>
        format==DSASignatureFormat.IeeeP1363FixedFieldConcatenation && algorithm==HashAlgorithmName.SHA256 &&
        key.KeySize==256 && signature.Length==64 && key.VerifyData(bytes,signature,algorithm);
}
