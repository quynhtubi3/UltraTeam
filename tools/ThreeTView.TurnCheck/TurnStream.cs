using System.Buffers.Binary;
using System.Security.Cryptography;

namespace ThreeTView.TurnCheck;

// RFC 8656 sections 11 and 12.5. One reader and one writer per TLS connection.
internal static class TurnStream {
    const uint Magic=0x2112A442;
    static int Size(ReadOnlySpan<byte> prefix){
        int type=BinaryPrimitives.ReadUInt16BigEndian(prefix);
        int length=BinaryPrimitives.ReadUInt16BigEndian(prefix[2..]);
        if(type is >=0x4000 and <=0x4fff)return 4+length;
        if(type>=0x4000 || length%4!=0)throw new InvalidDataException();
        return 20+length;
    }
    static void Validate(ReadOnlySpan<byte> frame){
        if(frame.Length<4 || Size(frame)!=frame.Length ||
           (frame[0]<0x40 && BinaryPrimitives.ReadUInt32BigEndian(frame[4..])!=Magic))
            throw new InvalidDataException();
    }
    public static async Task<byte[]> ReadAsync(Stream stream,CancellationToken token){
        byte[] header=new byte[4];
        await stream.ReadExactlyAsync(header,token);
        int size=Size(header);
        var buffer=new byte[(size+3)&~3];
        header.CopyTo(buffer,0);
        await stream.ReadExactlyAsync(buffer.AsMemory(4),token);
        Validate(buffer.AsSpan(0,size));
        if(size!=buffer.Length)Array.Resize(ref buffer,size);
        return buffer;
    }
    public static async Task WriteAsync(Stream stream,ReadOnlyMemory<byte> frame,CancellationToken token){
        Validate(frame.Span);
        if(frame.Length%4==0){await stream.WriteAsync(frame,token);return;}
        byte[] padded=new byte[(frame.Length+3)&~3];
        frame.CopyTo(padded);
        await stream.WriteAsync(padded,token);
    }
    // First Allocate message only. No username, password, PIN, token or session.
    public static byte[] ChallengeRequest(){
        byte[] request=[0,3,0,8,0x21,0x12,0xa4,0x42,0,0,0,0,0,0,0,0,0,0,0,0,
                        0,0x19,0,4,17,0,0,0];
        RandomNumberGenerator.Fill(request.AsSpan(8,12));
        return request;
    }
    public static bool ChallengeReceived(ReadOnlySpan<byte> request,ReadOnlySpan<byte> reply){
        Validate(reply);
        if(request.Length!=28 || BinaryPrimitives.ReadUInt16BigEndian(reply)!=0x0113 ||
           !reply.Slice(8,12).SequenceEqual(request.Slice(8,12)))return false;
        bool unauthorized=false,realm=false,nonce=false;
        for(int offset=20;offset<reply.Length;){
            int attr=BinaryPrimitives.ReadUInt16BigEndian(reply[offset..]);
            int n=BinaryPrimitives.ReadUInt16BigEndian(reply[(offset+2)..]);
            offset+=4;
            if(n>reply.Length-offset)return false;
            if(attr==9){
                if(unauthorized || n<4 || reply[offset+2]!=4 || reply[offset+3]!=1)return false;
                unauthorized=true;
            }
            if(attr==0x14)realm=n>0;
            if(attr==0x15)nonce=n>0;
            offset+=(n+3)&~3;
        }
        return unauthorized && realm && nonce;
    }
}
