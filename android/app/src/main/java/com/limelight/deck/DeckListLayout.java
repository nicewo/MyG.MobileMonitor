package com.limelight.deck;

/** Karo içindeki kaydırılabilir listenin ölçüleri ve parmak hareketinin yönü. Android sınıfı kullanmaz. */
final class DeckListLayout {
    static final int UNDECIDED = 0, HORIZONTAL = 1, VERTICAL = 2;

    private float width, height, minRow = 1, scroll;
    private int columns = 1, count;

    /** @param height listenin görünen yüksekliği (başlık hariç) */
    void set(float width, float height, float minRow, int columns, int count) {
        this.width = width; this.height = Math.max(0, height); this.minRow = minRow; this.columns = Math.max(1, columns); this.count = count;
        scrollTo(scroll);   // liste kısaldıysa boşlukta kalmasın
    }

    private int visibleRows() { return Math.max(1, (int) (height / minRow)); }
    private int rows() { return (count + columns - 1) / columns; }

    float rowHeight() { return Math.max(minRow, height / visibleRows()); }
    float cellWidth() { return width / columns; }
    float cellLeft(int i) { return i % columns * cellWidth(); }
    /** Kaydırma uygulanmış üst kenar; listenin üstüne göre. */
    float rowTop(int i) { return i / columns * rowHeight() - scroll; }
    boolean isVisible(int i) { return rowTop(i) < height && rowTop(i) + rowHeight() > 0; }

    float scroll() { return scroll; }
    float maxScroll() { return Math.max(0, rows() <= visibleRows() && height >= minRow ? 0 : rows() * rowHeight() - height); }
    void scrollTo(float y) { scroll = Math.max(0, Math.min(maxScroll(), y)); }
    /** @param by artı: aşağıdaki satırlara doğru */
    boolean canScroll(float by) { return by > 0 ? scroll < maxScroll() : scroll > 0; }

    /** @return satır yoksa -1 */
    int indexAt(float x, float y) {
        if (x < 0 || x >= width || y < 0 || y >= height) return -1;
        int i = (int) ((y + scroll) / rowHeight()) * columns + Math.min(columns - 1, (int) (x / cellWidth()));
        return i < count ? i : -1;
    }

    /** Eşik aşılınca baskın yön bir kez seçilir: yatay kaydırıcıyı, dikey listeyi oynatır. */
    static int direction(float dx, float dy, float slop) {
        if (Math.max(Math.abs(dx), Math.abs(dy)) <= slop) return UNDECIDED;
        return Math.abs(dx) > Math.abs(dy) ? HORIZONTAL : VERTICAL;
    }
}
