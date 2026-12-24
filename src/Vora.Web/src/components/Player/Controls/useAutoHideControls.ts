import { useEffect, useState } from 'react';

interface UseAutoHideControlsOptions {
    isMinimized: boolean;
    isPlaying: boolean;
    keepVisibleWhen?: boolean;
    delayMs?: number;
}

export function useAutoHideControls({
    isMinimized,
    isPlaying,
    keepVisibleWhen = false,
    delayMs = 3000
}: UseAutoHideControlsOptions): boolean {
    const [showControls, setShowControls] = useState(true);

    useEffect(() => {
        if (isMinimized) {
            const id = window.setTimeout(() => setShowControls(true), 0);
            return () => window.clearTimeout(id);
        }

        let timeoutId: number;
        const handleActivity = () => {
            setShowControls(true);
            window.clearTimeout(timeoutId);
            timeoutId = window.setTimeout(() => {
                if (isPlaying && !keepVisibleWhen) setShowControls(false);
            }, delayMs);
        };

        window.addEventListener('mousemove', handleActivity);
        window.addEventListener('pointerdown', handleActivity, true);
        window.addEventListener('keydown', handleActivity);
        return () => {
            window.removeEventListener('mousemove', handleActivity);
            window.removeEventListener('pointerdown', handleActivity, true);
            window.removeEventListener('keydown', handleActivity);
            window.clearTimeout(timeoutId);
        };
    }, [isMinimized, isPlaying, keepVisibleWhen, delayMs]);

    return showControls;
}
