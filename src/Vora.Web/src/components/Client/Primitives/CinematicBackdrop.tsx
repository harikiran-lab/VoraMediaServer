import { useEffect, useRef, useState, type ReactNode } from 'react';
import { thumbUrl } from '../../../utils/thumbnails';

export type BackdropIntensity = 'hero' | 'detail' | 'ambient';

// 'scrim' darkens the artwork under a full-bleed layout so overlaid text stays
// legible. 'edge' instead dissolves the artwork itself at the left and bottom
// edges, so it can sit beside content rather than behind it and melt into the
// page. Edge fading uses nested masks — one axis each — rather than
// mask-composite, which is still uneven across engines.
export type BackdropMask = 'scrim' | 'edge';

interface CinematicBackdropProps {
    src?: string | null;
    intensity?: BackdropIntensity;
    mask?: BackdropMask;
    parallax?: boolean;
    fill?: boolean;
    transitionKey?: string | number;
    className?: string;
    // Drawn over the artwork, inside the same masks: a trailer playing in
    // place of the image. The artwork's cross-fade between titles leaves it
    // alone, so a trailer the next title shares plays on through the change.
    children?: ReactNode;
}

const HORIZONTAL_FADE = 'linear-gradient(to right, transparent 0%, color-mix(in srgb, var(--vora-bg-canvas) 15%, transparent) 14%, color-mix(in srgb, var(--vora-bg-canvas) 60%, transparent) 32%, var(--vora-bg-canvas) 58%)';
const VERTICAL_FADE = 'linear-gradient(to bottom, var(--vora-bg-canvas) 0%, var(--vora-bg-canvas) 42%, color-mix(in srgb, var(--vora-bg-canvas) 55%, transparent) 74%, transparent 100%)';

const HEIGHT_BY_INTENSITY: Record<BackdropIntensity, string> = {
    hero: '50vh',
    detail: '70vh',
    ambient: '30vh',
};

export default function CinematicBackdrop({ src, intensity = 'detail', mask = 'scrim', parallax, fill, transitionKey, className, children }: CinematicBackdropProps) {
    const [currentSrc, setCurrentSrc] = useState<string | null>(src ?? null);
    const [opacity, setOpacity] = useState<number>(src ? 1 : 0);
    const lastKeyRef = useRef<string | number | undefined>(transitionKey);
    const containerRef = useRef<HTMLDivElement | null>(null);

    useEffect(() => {
        const key = transitionKey ?? src ?? undefined;
        if (key === lastKeyRef.current) return;
        lastKeyRef.current = key;
        queueMicrotask(() => setOpacity(0));
        const t = window.setTimeout(() => {
            setCurrentSrc(src ?? null);
            setOpacity(src ? 1 : 0);
        }, 320);
        return () => window.clearTimeout(t);
    }, [src, transitionKey]);

    useEffect(() => {
        if (!parallax || typeof window === 'undefined') return;
        const reduce = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
        if (reduce) return;
        const onScroll = () => {
            const el = containerRef.current;
            if (!el) return;
            const offset = window.scrollY * 0.4;
            el.style.transform = `translate3d(0, ${offset}px, 0)`;
        };
        window.addEventListener('scroll', onScroll, { passive: true });
        return () => window.removeEventListener('scroll', onScroll);
    }, [parallax]);

    const height = fill ? '100%' : HEIGHT_BY_INTENSITY[intensity];
    const minHeight = fill ? undefined : intensity === 'detail' ? 540 : intensity === 'hero' ? 420 : 240;

    const art = (
        <div ref={containerRef} className="absolute inset-0 will-change-transform">
            <div
                data-testid="backdrop-art"
                className="absolute inset-0"
                style={{
                    transition: 'opacity 560ms var(--vora-ease-out, ease-out)',
                    opacity,
                    backgroundImage: currentSrc ? `url("${thumbUrl(currentSrc, intensity === 'hero' ? 1920 : 1280, 'backdrop')}")` : 'none',
                    backgroundSize: 'cover',
                    backgroundPosition: 'center 20%',
                    backgroundColor: mask === 'edge' ? 'transparent' : 'var(--vora-bg-sunken)',
                }}
            />
            {children}
        </div>
    );

    if (mask === 'edge') {
        return (
            <div
                className={`relative w-full overflow-hidden ${className ?? ''}`}
                style={{
                    height,
                    minHeight,
                    WebkitMaskImage: HORIZONTAL_FADE,
                    maskImage: HORIZONTAL_FADE,
                }}
                aria-hidden="true"
            >
                <div
                    className="absolute inset-0"
                    style={{ WebkitMaskImage: VERTICAL_FADE, maskImage: VERTICAL_FADE }}
                >
                    {art}
                </div>
            </div>
        );
    }

    return (
        <div
            className={`relative w-full overflow-hidden ${className ?? ''}`}
            style={{ height, minHeight }}
            aria-hidden="true"
        >
            {art}
            <div
                className="absolute inset-0 pointer-events-none"
                style={{
                    backgroundImage: intensity === 'detail'
                        ? 'linear-gradient(180deg, color-mix(in srgb, var(--vora-bg-canvas) 35%, transparent) 0%, color-mix(in srgb, var(--vora-bg-canvas) 15%, transparent) 20%, color-mix(in srgb, var(--vora-bg-canvas) 55%, transparent) 60%, var(--vora-bg-canvas) 96%)'
                        : 'linear-gradient(180deg, transparent 0%, transparent 30%, var(--vora-bg-canvas) 96%)',
                }}
            />
            <div
                className="absolute inset-0 pointer-events-none"
                style={{
                    backgroundImage: intensity === 'detail'
                        ? 'linear-gradient(90deg, color-mix(in srgb, var(--vora-bg-canvas) 78%, transparent) 0%, color-mix(in srgb, var(--vora-bg-canvas) 55%, transparent) 35%, color-mix(in srgb, var(--vora-bg-canvas) 15%, transparent) 70%, transparent 100%)'
                        : 'linear-gradient(90deg, color-mix(in srgb, var(--vora-bg-canvas) 55%, transparent) 0%, transparent 65%)',
                }}
            />
        </div>
    );
}
