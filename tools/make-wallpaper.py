"""Turn a video into a light, seamless desktop wallpaper: cut to 16:10, no sound, no jump where it
starts again, and on request only the pictures that are really new. The source is only read.

One reference picture and no B-pictures: the decoder then keeps few pictures in memory. Measured in
the player process: 25 MB instead of 78 MB.

    python make-wallpaper.py <ffmpeg> <video> <out folder>/<name>

writes <name>.mp4, <name>.jpg and <name>-small.jpg. TryMe looks for them in the folder Wallpaper beside
TryMe.exe, under the names in TryMe/Scene.cs: ae86, train and ocean. The three videos that the colours
there were chosen for were made with
    ae86   --fps 60 --blend 8
    train  --fps 24 --new 0.5 --blend 0
    ocean  --fps 30 --new 0.28 --blend 0 --cut 0
Needs numpy, and an ffmpeg with libx264.
"""
import argparse, os, re, shutil, subprocess, sys
import numpy as np

args = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
args.add_argument('ffmpeg')
args.add_argument('video')
args.add_argument('out', help='folder and name without an ending, for example dist/Wallpaper/ocean')
args.add_argument('--fps', type=float, help='pictures per second of the result (default: those of the video)')
args.add_argument('--new', type=float, help='keep only pictures that differ this much from the one before (default: all)')
args.add_argument('--blend', type=int, default=8, help='so many pictures of the end melt into the start (default: 8)')
args.add_argument('--cut', type=float, default=0.5, help='what is cut off a wide video: 0 = all on the right, 1 = all on the left (default: 0.5)')
args.add_argument('--crf', type=int, default=20, help='quality of the H.264 video, lower is better (default: 20)')
args = args.parse_args()

FF, VIDEO, OUT = shutil.which(args.ffmpeg), args.video, args.out
if not FF or not os.path.isfile(VIDEO):
    sys.exit(f'not found: {VIDEO if FF else args.ffmpeg}')
FF = os.path.abspath(FF)  # Windows starts no program from a relative path with slashes
if os.path.exists(f'{OUT}.mp4') and os.path.samefile(VIDEO, f'{OUT}.mp4'):
    sys.exit(f'{VIDEO} would be written over by its own result; give another folder or name')
os.makedirs(os.path.dirname(OUT) or '.', exist_ok=True)
W, H = 2560, 1600
IDLE = 0x40  # IDLE_PRIORITY_CLASS: everything else on the PC goes first


def own_rate():
    about = subprocess.run([FF, '-hide_banner', '-i', VIDEO], stderr=subprocess.PIPE, creationflags=IDLE).stderr.decode('utf-8', 'replace')
    rate = re.search(r'Video:.*?([\d.]+) fps', about)
    return float(rate[1]) if rate else sys.exit(f'{VIDEO}: no video in it, or ffmpeg cannot tell its pictures per second; give --fps')


def new_pictures(limit):
    raw = subprocess.run([FF, '-v', 'error', '-i', VIDEO, '-vf', 'scale=320:180', '-f', 'rawvideo', '-pix_fmt', 'gray', '-'],
                         stdout=subprocess.PIPE, check=True, creationflags=IDLE).stdout
    a = np.frombuffer(raw, np.uint8).reshape(-1, 180, 320).astype(np.int16)
    step = np.array([np.abs(a[i] - a[i - 1]).mean() for i in range(1, len(a))])
    keep = [0] + [i + 1 for i in np.flatnonzero(step > limit)] if limit else list(range(len(a)))
    seam = np.abs(a[keep[-1]] - a[0]).mean()
    usual = np.median(step[np.array(keep[1:]) - 1])
    if limit and seam < usual * 0.35:  # the last picture is the first one again
        keep.pop()
    return set(keep), len(a), float(seam), float(usual)


fps, blend = args.fps or own_rate(), args.blend
keep, total, seam, usual = new_pictures(args.new)
if len(keep) <= 2 * blend:
    sys.exit(f'{VIDEO}: only {len(keep)} pictures, too few for --blend {blend}')
size = W * H * 3 // 2
crop = f"crop=w='min(iw,ih*{W}/{H})':h='min(ih,iw*{H}/{W})':x=(iw-ow)*{args.cut}:y=(ih-oh)/2,scale={W}:{H}:flags=lanczos"
read = subprocess.Popen([FF, '-v', 'error', '-i', VIDEO, '-an', '-vf', crop, '-f', 'rawvideo', '-pix_fmt', 'yuv420p', '-'],
                        stdout=subprocess.PIPE, creationflags=IDLE, bufsize=size)
write = subprocess.Popen([FF, '-v', 'error', '-y', '-f', 'rawvideo', '-pix_fmt', 'yuv420p', '-s', f'{W}x{H}', '-r', f'{fps:g}',
                          '-color_range', 'tv', '-colorspace', 'bt709', '-color_primaries', 'bt709', '-color_trc', 'bt709', '-i', '-',
                          '-c:v', 'libx264', '-preset', 'slow', '-crf', str(args.crf), '-profile:v', 'high', '-refs', '1', '-bf', '0',
                          '-x264-params', 'aq-mode=3:open-gop=0', '-color_range', 'tv', '-colorspace', 'bt709', '-color_primaries', 'bt709',
                          '-color_trc', 'bt709', '-pix_fmt', 'yuv420p', '-an', '-movflags', '+faststart', f'{OUT}.mp4'],
                         stdin=subprocess.PIPE, creationflags=IDLE)
head, tail, count = [], [], 0
for i in range(total):
    picture = read.stdout.read(size)
    if len(picture) < size:
        break
    if i not in keep:
        continue
    if len(head) < blend:
        head.append(picture)
        continue
    tail.append(picture)
    if len(tail) > blend:
        write.stdin.write(tail.pop(0))
        count += 1
for k in range(len(tail)):  # the end melts into the start
    w = (k + 1) / (blend + 1)
    a, b = np.frombuffer(tail[k], np.uint8).astype(np.float32), np.frombuffer(head[k], np.uint8).astype(np.float32)
    write.stdin.write((a * (1 - w) + b * w + 0.5).astype(np.uint8).tobytes())
    count += 1
write.stdin.close()
if write.wait() or read.wait():
    sys.exit(f'{VIDEO}: ffmpeg failed')
# Every JPEG reader expects BT.601 colours; without the conversion the still is up to 13 steps off the video.
still = 'scale=in_color_matrix=bt709:in_range=tv:out_color_matrix=bt601:out_range=pc:flags=accurate_rnd+full_chroma_int,format=yuvj444p'
subprocess.run([FF, '-v', 'error', '-y', '-i', f'{OUT}.mp4', '-frames:v', '1', '-vf', still, '-q:v', '2', f'{OUT}.jpg'], check=True, creationflags=IDLE)
# For the Themes panel: 371 x 232 at 225 %.
subprocess.run([FF, '-v', 'error', '-y', '-i', f'{OUT}.jpg', '-vf', 'scale=836:522:flags=lanczos', '-q:v', '3', f'{OUT}-small.jpg'], check=True, creationflags=IDLE)
print(f'{OUT}: {total} -> {count} pictures, {count / fps:.2f} s at {fps:g}/s, seam {seam:.2f} (usual step {usual:.2f})')
