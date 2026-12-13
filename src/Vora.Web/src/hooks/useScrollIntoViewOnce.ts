import { useCallback, useRef } from 'react';

// A ref for the element a page was opened to show: it is scrolled to the middle
// of the view the first time it appears, and left alone after that so the
// person can scroll away.
export function useScrollIntoViewOnce(enabled: boolean) {
    const done = useRef(false);
    return useCallback((element: HTMLElement | null) => {
        if (!enabled || done.current || !element) return;
        done.current = true;
        element.scrollIntoView({ block: 'center' });
    }, [enabled]);
}
