using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace ThreeTView.TurnCheck;

// Isolated TURN diagnostic only. Never used to authorize a desktop session.
internal sealed class RelayProbe {
    public string Stage { get; private set; } = "challenge";
    const int Integrity = 8, Lifetime = 0x0d, Relayed = 0x16;
    static ushort U16(byte[] bytes, int offset) => BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(offset));
    static void Put(byte[] bytes, int offset, int value) =>
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(offset), checked((ushort)value));

    // Only consume attributes covered by MESSAGE-INTEGRITY. A trailing fingerprint
    // changes the wire length, so adjust the length before verifying (RFC 8489 §14.5).
    internal static Dictionary<int,byte[]> Parse(byte[] frame, byte[]? key) {
        var attrs = new Dictionary<int,byte[]>();
        if (frame.Length < 20 || U16(frame,2) != frame.Length-20 || frame.Length%4 != 0)
            throw new InvalidDataException();
        for (int i=20; i<frame.Length;) {
            int type=U16(frame,i), size=U16(frame,i+2);
            if (size>frame.Length-i-4) throw new InvalidDataException();
            if (type==Integrity && key!=null) {
                if (size!=20) throw new InvalidDataException();
                var signed=frame[..i];
                Put(signed,2,i+4);
                if (!CryptographicOperations.FixedTimeEquals(HMACSHA1.HashData(key,signed),frame.AsSpan(i+4,20)))
                    throw new InvalidDataException();
                return attrs;
            }
            if (type is 0x14 or 0x15 or Lifetime or Relayed &&
                !attrs.TryAdd(type,frame.AsSpan(i+4,size).ToArray())) throw new InvalidDataException();
            i+=4+((size+3)&~3);
        }
        if (key!=null) throw new InvalidDataException();
        return attrs;
    }

    // Cloudflare short-lived ASCII credentials, classic TURN long-term auth.
    static byte[] Request(int method, byte[] user, byte[] realm, byte[] nonce, byte[] key, bool release) {
        var bytes=new byte[4096];
        Put(bytes,0,method);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(4),0x2112a442);
        RandomNumberGenerator.Fill(bytes.AsSpan(8,12));
        int i=20;
        void Add(int type, byte[] data) {
            Put(bytes,i,type);
            Put(bytes,i+2,data.Length);
            data.CopyTo(bytes,i+4);
            i+=4+((data.Length+3)&~3);
        }
        if (method==3) Add(0x19,[17,0,0,0]);
        Add(Lifetime,[0,0,0,release?(byte)0:(byte)60]);
        Add(6,user);
        Add(0x14,realm);
        Add(0x15,nonce);
        Put(bytes,2,i+4);
        Add(Integrity,HMACSHA1.HashData(key,bytes.AsSpan(0,i)));
        return bytes[..i];
    }

    public async Task RunAsync(Stream tls, string username, string password, CancellationToken token) {
        var initial=TurnStream.ChallengeRequest();
        await TurnStream.WriteAsync(tls,initial,token);
        var challenge=await TurnStream.ReadAsync(tls,token);
        if (!TurnStream.ChallengeReceived(initial,challenge)) throw new InvalidDataException();
        var attrs=Parse(challenge,null);
        var realm=attrs[0x14];
        var nonce=attrs[0x15];
        if (realm.Length is <1 or >763 || nonce.Length is <1 or >763 ||
            realm.Any(b=>b<32 || b>=127) ||
            username.Length is <1 or >512 || password.Length is <1 or >512 ||
            !username.All(char.IsAscii) || !password.All(char.IsAscii)) throw new InvalidDataException();
        var user=Encoding.ASCII.GetBytes(username);
        byte[] material=Encoding.ASCII.GetBytes($"{username}:{Encoding.ASCII.GetString(realm)}:{password}");
        var key=MD5.HashData(material);
        CryptographicOperations.ZeroMemory(material);
        async Task Exchange(int method, bool release, CancellationToken ct) {
            var request=Request(method,user,realm,nonce,key,release);
            await TurnStream.WriteAsync(tls,request,ct);
            var reply=await TurnStream.ReadAsync(tls,ct);
            if (U16(reply,0)!=(method|0x100) || !request.AsSpan(8,12).SequenceEqual(reply.AsSpan(8,12)))
                throw new InvalidDataException();
            var response=Parse(reply,key);
            if (!response.TryGetValue(Lifetime,out var seconds) || seconds.Length!=4 ||
                (BinaryPrimitives.ReadUInt32BigEndian(seconds)==0)!=release) throw new InvalidDataException();
            if (method==3 && (!response.TryGetValue(Relayed,out var address) ||
                !(address is [0,1, ..] && address.Length==8 || address is [0,2, ..] && address.Length==20) ||
                U16(address,2)==0x2112)) throw new InvalidDataException();
        }
        Stage="allocate";
        try {
            await Exchange(3,false,token);
            Stage="refresh";
            await Exchange(4,false,token);
            // On an interrupted read the TLS stream may no longer be aligned.
            // Caller closes it immediately instead of reusing it for another request.
            Stage="release";
            using var cleanup=new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await Exchange(4,true,cleanup.Token);
            Stage="complete";
        } finally { CryptographicOperations.ZeroMemory(key); }
    }
}
