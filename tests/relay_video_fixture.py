"""Rebuild the synthetic motion sample with PyAV 19.1. No desktop input."""
from fractions import Fraction
from pathlib import Path
import av
import numpy as np
import re
import struct

codec = av.CodecContext.create("libx264","w")
codec.width,codec.height = 320,180
codec.pix_fmt = "yuv420p"
codec.time_base = Fraction(1,30)
codec.options = dict(preset="ultrafast",tune="zerolatency",profile="baseline",
                     crf="21",g="30",threads="1")
data = bytearray()
decoder = av.CodecContext.create("h264","r")
y,x = np.indices((180,320))
for i in range(30):
    rgb = np.stack([(x+i*5)%256,(y*2+i*3)%256,((x//24+y//24+i//5)%2)*170+35],axis=-1).astype("uint8")
    rgb[60:112,i*9:i*9+52,:] = [255,245,25]
    frame = av.VideoFrame.from_ndarray(rgb,format="rgb24").reformat(format="yuv420p")
    frame.pts = i
    packet, = codec.encode(frame)
    units = re.split(b"\\x00\\x00\\x00?\\x01",bytes(packet))
    payload = b"".join(b"\0\0\0\1"+u for u in units if u and (u[0]&31)!=6)
    decoded, = decoder.decode(av.Packet(payload))
    assert decoded.width==320 and decoded.height==180
    data.extend(struct.pack("<I",len(payload))+payload)
assert not codec.encode(None)
Path(__file__).with_name("relay_motion.bin").write_bytes(data)
print(f"Decoded 30 frames, sample bytes={len(data)}")
