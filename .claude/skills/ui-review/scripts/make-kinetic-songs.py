import wave, struct, math, random, sys, array, os
# Test songs for the kinetic lyrics without ffmpeg: WAV files with an ID3 chunk (title, artist, album, lyrics).
# A kick at 120 BPM, sung-like notes in the middle on each word, noise at the sides.
out_dir = sys.argv[1]
rate, seconds = 44100, 64

LINES = [
    "Under the neon lights tonight",
    "We ride",
    "The endless highway home",
    "Burning like fire in the rain",
    "Hold on",
    "Don't let go of the night",
    "Neon words are falling down on me",
    "RUN!",
    "Under the neon lights tonight",
    "We ride the endless highway home",
    "Stars are falling",
    "And I remember everything you said to me that summer",
    "Neon words",
]

# A song that has something for every twist: words that act out what they mean, a refrain with a picture,
# backing vocals in brackets, a shouted word, a word said twice, a colour.
EFFECT_LINES = [
    "Heart of fire burning bright",
    "Cold as ice in the winter",
    "Tears fall like rain (like rain)",
    "In the dark of the night",
    "We fly so high (so high)",
    "Falling for you",
    "Heart of fire burning bright",
    "My world is broken",
    "Run run through the gold",
    "Whisper my name",
    "FIRE!",
    "Heart of fire burning bright",
    "So tough so tough",
]

# A song that keeps naming two colours, with backing vocals that echo the line and ones that say something
# else, and things there are pictures of in the verses.
COLOUR_LINES = [
    "I see a red door",
    "Paint it black (paint it black)",
    "No more stars in the sky (hold on tight)",
    "Black as night black as coal",
    "A red sun going down",
    "Paint it black (paint it black)",
    "We ride on (never look back)",
    "Paint it black (paint it black)",
]

def synth(word_timed, lines=LINES, seed=None):
    random.seed(seed if seed is not None else 9 if word_timed else 5)
    n = rate * seconds
    left = array.array('f', [0.0]) * n
    right = array.array('f', [0.0]) * n
    for i in range(n):
        left[i] = 0.015 * (random.random() * 2 - 1)
        right[i] = 0.015 * (random.random() * 2 - 1)
    t = 0.5
    while t < seconds - 1:
        a = int(t * rate)
        for i in range(int(0.06 * rate)):
            v = 0.5 * math.exp(-i / (0.015 * rate)) * math.sin(2 * math.pi * 60 * i / rate)
            left[a + i] += v; right[a + i] += v
        t += 0.5
    pitches = [233, 277, 208, 311, 262, 349] if word_timed else [220, 262, 196, 294, 247, 330]
    if lines is not LINES: pitches = [247, 294, 220, 330, 277, 370]
    lrc = []
    start = 5.0
    for k, text in enumerate(lines):
        words = text.split()
        step = 0.5 if len(words) <= 3 else 0.33
        times = [start + i * step for i in range(len(words))]
        level = 0.1 if k % 4 == 0 else 0.22
        for w, tw in enumerate(times):
            hz = pitches[(k + w) % len(pitches)]
            a = int(tw * rate); cnt = int((step - 0.05) * rate)
            for i in range(cnt):
                env = min(1, i / (rate * 0.01)) * min(1, (cnt - i) / (rate * 0.03))
                v = sum(math.sin(2 * math.pi * hz * h * i / rate) / h for h in range(1, 6)) * level * env
                left[a + i] += v; right[a + i] += v
        def stamp(x): return "%02d:%05.2f" % (int(x // 60), x % 60)
        if word_timed:
            lrc.append("[%s]" % stamp(times[0]) + " ".join("<%s>%s" % (stamp(tw), w) for w, tw in zip(words, times)) + "<%s>" % stamp(times[-1] + step))
        else:
            lrc.append("[%s]%s" % (stamp(times[0]), text))
        start = times[-1] + step + 1.2
    return left, right, "\n".join(lrc)

def frame(fid, payload):
    n = len(payload)  # ID3v2.4: frame sizes are "syncsafe", 7 bits per byte
    return fid.encode() + bytes([(n >> 21) & 0x7F, (n >> 14) & 0x7F, (n >> 7) & 0x7F, n & 0x7F]) + b'\x00\x00' + payload

def text_frame(fid, text):
    return frame(fid, b'\x03' + text.encode('utf-8'))

def png(size=300):
    # A cover without an image library: teal with an orange sun, written as a plain PNG.
    import zlib
    rows = bytearray()
    for y in range(size):
        rows.append(0)
        for x in range(size):
            d = ((x - size * 0.62) ** 2 + (y - size * 0.4) ** 2) ** 0.5
            rows += bytes((240, 130, 30)) if d < size * 0.22 else bytes((20, 110 + y * 60 // size, 130))
    def chunk(kind, data):
        return struct.pack('>I', len(data)) + kind + data + struct.pack('>I', zlib.crc32(kind + data) & 0xffffffff)
    return b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', size, size, 8, 2, 0, 0, 0)) + chunk(b'IDAT', zlib.compress(bytes(rows))) + chunk(b'IEND', b'')

def write(path, title, album, word_timed, lyrics=True, lines=LINES, seed=None):
    left, right, lrc = synth(word_timed, lines, seed)
    if lines is not LINES: print(title + ':\n' + lrc)
    if not lyrics:
        # Another song as far as the library can tell: the same notes, quieter on one side.
        for i in range(len(left)): left[i] *= 0.6
    n = len(left)
    data = array.array('h', [0]) * (n * 2)
    for i in range(n):
        data[2 * i] = max(-32767, min(32767, int(left[i] * 32767)))
        data[2 * i + 1] = max(-32767, min(32767, int(right[i] * 32767)))
    pcm = data.tobytes()
    frames = text_frame('TIT2', title) + text_frame('TPE1', 'Test Band') + text_frame('TALB', album)
    if lyrics: frames += frame('USLT', b'\x03eng\x00' + lrc.encode('utf-8'))
    if word_timed:
        frames += frame('APIC', b'\x03image/png\x00\x03\x00' + png())
    size = len(frames)
    syncsafe = bytes([(size >> 21) & 0x7F, (size >> 14) & 0x7F, (size >> 7) & 0x7F, size & 0x7F])
    id3 = b'ID3\x04\x00\x00' + syncsafe + frames
    if len(id3) % 2: id3 += b'\x00'
    fmt = struct.pack('<HHIIHH', 1, 2, rate, rate * 4, 4, 16)
    body = b'WAVE' + b'fmt ' + struct.pack('<I', len(fmt)) + fmt + b'data' + struct.pack('<I', len(pcm)) + pcm + b'id3 ' + struct.pack('<I', len(id3)) + id3
    with open(path, 'wb') as f:
        f.write(b'RIFF' + struct.pack('<I', len(body)) + body)

os.makedirs(os.path.join(out_dir, 'line'), exist_ok=True)
os.makedirs(os.path.join(out_dir, 'word'), exist_ok=True)
write(os.path.join(out_dir, 'line', 'line.wav'), 'Endless Highway', 'Line Timed', False)
write(os.path.join(out_dir, 'word', 'word.wav'), 'Neon Words', 'Word Timed', True)
os.makedirs(os.path.join(out_dir, 'none'), exist_ok=True)
write(os.path.join(out_dir, 'none', 'none.wav'), 'Quiet Hours', 'No Lyrics', False, lyrics=False)
os.makedirs(os.path.join(out_dir, 'effects'), exist_ok=True)
write(os.path.join(out_dir, 'effects', 'effects.wav'), 'Heart of Fire', 'Effects', True, lines=EFFECT_LINES, seed=21)
os.makedirs(os.path.join(out_dir, 'colours'), exist_ok=True)
write(os.path.join(out_dir, 'colours', 'colours.wav'), 'Black and Red', 'Colours', True, lines=COLOUR_LINES, seed=33)
print('ok')
