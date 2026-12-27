package com.limelight.deck;

/** Süren tek ekran ya da ses isteği. Sonucu PC'nin yanıtı ya da süre belirler; istek tek başına durumu değiştirmez. */
public final class SessionRequest {
    /** PC'nin yanıt vermesi için beklenen süre. */
    public static final long TIMEOUT_MS = 5_000;

    private String id, target;
    private long deadline;

    /**
     * @param id     gönderilen mesajın kimliği; null: gönderilemedi
     * @param target istenen seçenek (ör. "mirror"); ilerleme bunun üstünde gösterilir
     * @return false: gönderilemedi ya da başka istek sürüyor
     */
    public boolean start(String id, String target, long now) {
        if (id == null || isPending()) return false;
        this.id = id;
        this.target = target;
        deadline = now + TIMEOUT_MS;
        return true;
    }

    public boolean isPending() { return id != null; }
    public boolean isPendingFor(String target) { return isPending() && target.equals(this.target); }

    /**
     * Yanıt ya da hata geldi.
     * @return bu isteğin yanıtıydı; süresi dolmuş isteğin geç yanıtında false
     */
    public boolean finish(String replyTo) {
        if (id == null || !id.equals(replyTo)) return false;
        cancel();
        return true;
    }

    /** @return süre doldu ve istek bırakıldı */
    public boolean expire(long now) {
        if (id == null || now < deadline) return false;
        cancel();
        return true;
    }

    public void cancel() {
        id = null;
        target = null;
    }
}
