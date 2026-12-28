package com.limelight.deck;

import java.util.ArrayDeque;

/**
 * PC sesinin titreşim tamponu. Hedef doluluk takılma oldukça büyür, uzun süre sorunsuz çalınca küçülür. Biriken fazlalık
 * atılır: gecikme kalıcı olarak büyümez. Saat kullanmaz; süre, çalınan 10 ms'lik parçalarla ölçülür.
 */
final class PcmBuffer {
    static final int CHUNK_BYTES = 48_000 / 100 * 4;
    /** Hedef doluluk (parça = 10 ms). */
    static final int MIN = 3, START = 5, MAX = 10;
    /** Hedefin bu kadar üstüne çıkan yığılma beklenmeden atılır. */
    static final int SLACK = 5;
    /** Bu kadar parça takılmadan çalınca hedef bir küçülür (30 sn). */
    static final int CALM = 3_000;
    /** Doluluğun sürekli yüksek kaldığı bu aralıkta (2 sn) anlaşılır; saat kaymasını da giderir. */
    static final int WINDOW = 200;

    private final ArrayDeque<byte[]> queue = new ArrayDeque<>();
    private int target = START, calm, polls, lowest = Integer.MAX_VALUE;
    private boolean playing, ended;

    /** @param chunk 10 ms ses; boş dizi: ses durdu, tamponun boşalması takılma sayılmaz */
    synchronized void offer(byte[] chunk) {
        if (chunk.length == 0) ended = true;
        else if (chunk.length == CHUNK_BYTES) {
            ended = false;
            queue.add(chunk);
            if (queue.size() > target + SLACK) trim(target);
        }
        notifyAll();
    }

    /** @return sıradaki parça; null: sessizlik çal */
    synchronized byte[] poll() {
        if (!playing) {
            if (queue.isEmpty() || (!ended && queue.size() < target)) return null;
            playing = true;
            newWindow();
        }
        byte[] c = queue.poll();
        if (c == null) {
            playing = false;
            if (!ended) { target = Math.min(MAX, target + 2); calm = 0; }
            return null;
        }
        if (++calm >= CALM) { calm = 0; target = Math.max(MIN, target - 1); }
        lowest = Math.min(lowest, queue.size());
        if (++polls >= WINDOW) {
            if (lowest > target) trim(queue.size() - (lowest - target));
            newWindow();
        }
        return c;
    }

    private void newWindow() { polls = 0; lowest = Integer.MAX_VALUE; }

    /** En eskileri atar. */
    private void trim(int size) { while (queue.size() > size) queue.poll(); }

    synchronized void clear() { queue.clear(); playing = false; ended = true; }

    synchronized int size() { return queue.size(); }
    synchronized int target() { return target; }

    /** Çalınacak ses gelene kadar bekler. @return ses var */
    synchronized boolean await(long ms) throws InterruptedException {
        if (queue.isEmpty()) wait(ms);
        return !queue.isEmpty();
    }
}
