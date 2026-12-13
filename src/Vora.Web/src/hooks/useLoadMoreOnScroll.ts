import { useCallback, useEffect, useRef } from 'react';

const AHEAD = '600px';

// A ref for an element at the end of a paged list: when it comes within a
// screen of view, the next page loads. Nothing happens while disabled, or
// where the browser has no IntersectionObserver (the list's own button stays).
export function useLoadMoreOnScroll(enabled: boolean, loadMore: () => void) {
    const observer = useRef<IntersectionObserver | null>(null);
    const loadRef = useRef(loadMore);
    useEffect(() => { loadRef.current = loadMore; }, [loadMore]);
    useEffect(() => () => observer.current?.disconnect(), []);

    return useCallback((element: HTMLElement | null) => {
        observer.current?.disconnect();
        observer.current = null;
        if (!element || !enabled || typeof IntersectionObserver === 'undefined') return;
        observer.current = new IntersectionObserver(entries => {
            if (entries.some(entry => entry.isIntersecting)) loadRef.current();
        }, { rootMargin: AHEAD });
        observer.current.observe(element);
    }, [enabled]);
}
