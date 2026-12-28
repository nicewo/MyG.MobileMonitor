package com.limelight.deck;

import android.media.AudioAttributes;
import android.media.AudioFormat;
import android.media.AudioManager;
import android.media.AudioTrack;
import android.os.Build;
import android.os.Process;

import com.limelight.LimeLog;

/** {@link PcmBuffer}'daki sesi kendi iş parçacığında düşük gecikmeyle çalar. Ses yokken sessizlik yazar, uzun sürerse aygıtı duraklatır. */
final class PcAudioPlayer {
    static final AudioAttributes ATTRIBUTES = new AudioAttributes.Builder()
            .setUsage(AudioAttributes.USAGE_MEDIA).setContentType(AudioAttributes.CONTENT_TYPE_MUSIC).build();
    private static final int RATE = 48_000, FRAMES = RATE / 100;
    /** Aygıt tamponu 40 ms ile başlar, takılırsa 80 ms'ye kadar büyür. */
    private static final int BUFFER_CHUNKS = 4, MAX_BUFFER_CHUNKS = 8;
    private static final int IDLE_CHUNKS = 200;

    private final PcmBuffer buffer = new PcmBuffer();
    private volatile boolean running, silenced;
    private volatile float volume = 1;
    private Thread thread;

    void start() {
        if (running) return;
        running = true;
        thread = new Thread(this::run, "MyG-PcAudio");
        thread.start();
    }

    void stop() {
        running = false;
        if (thread != null) thread.interrupt();
        thread = null;
    }

    /** Ağ iş parçacığından gelir. */
    void offer(byte[] chunk) { if (!silenced) buffer.offer(chunk); }

    /** Bağlantı koptu: tamponun boşalması takılma sayılmaz. */
    void pause() { buffer.offer(new byte[0]); }

    /** Arama sırasında gelen ses atılır; bitince birikmiş ses değil, o anki ses çalar. */
    void setSilenced(boolean on) {
        silenced = on;
        if (on) buffer.clear();
    }

    void setVolume(float v) { volume = v; }

    private void run() {
        Process.setThreadPriority(Process.THREAD_PRIORITY_URGENT_AUDIO);
        byte[] silence = new byte[PcmBuffer.CHUNK_BYTES];
        AudioTrack track = null;
        float applied = 1;
        int idle = 0, underruns = 0;
        try {
            while (running) {
                if (track == null) {
                    track = open();
                    if (track == null) { Thread.sleep(500); continue; }
                    track.play();
                    applied = 1;
                    underruns = 0;
                }
                byte[] c = buffer.poll();
                idle = c == null ? idle + 1 : 0;
                if (idle > IDLE_CHUNKS) {
                    track.pause();
                    while (running && !buffer.await(1_000)) { /* PC sessiz */ }
                    if (!running) break;
                    track.play();
                    underruns = underrunsOf(track);
                    idle = 0;
                    continue;
                }
                if (applied != volume) track.setVolume(applied = volume);
                if (track.write(c == null ? silence : c, 0, PcmBuffer.CHUNK_BYTES) < 0) {   // ses aygıtı değişti
                    track.release();
                    track = null;
                    continue;
                }
                int now = underrunsOf(track);
                if (now > underruns) grow(track);
                underruns = now;
            }
        } catch (InterruptedException ignored) {
        } catch (IllegalStateException e) {
            LimeLog.warning("PC sesi çalınamadı: " + e);
        } finally {
            if (track != null) track.release();
        }
    }

    private static int underrunsOf(AudioTrack t) { return Build.VERSION.SDK_INT >= Build.VERSION_CODES.N ? t.getUnderrunCount() : 0; }

    private static void grow(AudioTrack t) {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.N) t.setBufferSizeInFrames(Math.min(t.getBufferCapacityInFrames(), t.getBufferSizeInFrames() + FRAMES));
    }

    private static AudioTrack open() {
        AudioFormat format = new AudioFormat.Builder().setSampleRate(RATE).setEncoding(AudioFormat.ENCODING_PCM_16BIT).setChannelMask(AudioFormat.CHANNEL_OUT_STEREO).build();
        int min = AudioTrack.getMinBufferSize(RATE, AudioFormat.CHANNEL_OUT_STEREO, AudioFormat.ENCODING_PCM_16BIT);
        boolean resizable = Build.VERSION.SDK_INT >= Build.VERSION_CODES.N;
        int bytes = Math.max(min, (resizable ? MAX_BUFFER_CHUNKS : BUFFER_CHUNKS) * PcmBuffer.CHUNK_BYTES);
        AudioTrack t = null;
        try {
            t = Build.VERSION.SDK_INT >= Build.VERSION_CODES.O
                    ? new AudioTrack.Builder().setAudioAttributes(ATTRIBUTES).setAudioFormat(format).setBufferSizeInBytes(bytes)
                            .setTransferMode(AudioTrack.MODE_STREAM).setPerformanceMode(AudioTrack.PERFORMANCE_MODE_LOW_LATENCY).build()
                    : new AudioTrack(ATTRIBUTES, format, bytes, AudioTrack.MODE_STREAM, AudioManager.AUDIO_SESSION_ID_GENERATE);
            if (t.getState() == AudioTrack.STATE_INITIALIZED) {
                if (resizable) t.setBufferSizeInFrames(BUFFER_CHUNKS * FRAMES);
                return t;
            }
        } catch (RuntimeException e) {
            LimeLog.warning("Ses aygıtı açılamadı: " + e);
        }
        if (t != null) t.release();
        return null;
    }
}
