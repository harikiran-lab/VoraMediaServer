import { afterEach, describe, expect, it, vi } from 'vitest';
import { act, render, screen } from '@testing-library/react';
import CinematicBackdrop from './CinematicBackdrop';

const opacityAbove = (element: HTMLElement, root: HTMLElement): string[] => {
    const seen: string[] = [];
    let node: HTMLElement | null = element.parentElement;
    while (node && node !== root) {
        if (node.style.opacity) seen.push(node.style.opacity);
        node = node.parentElement;
    }
    return seen;
};

describe('CinematicBackdrop', () => {
    afterEach(() => { vi.useRealTimers(); });

    it("cross-fades its artwork to the next title's, and leaves a trailer drawn over it showing", async () => {
        vi.useFakeTimers();
        const backdrop = (key: string, src: string) => (
            <CinematicBackdrop src={src} mask="edge" fill transitionKey={key}>
                <video data-testid="trailer" />
            </CinematicBackdrop>
        );
        const { container, rerender } = render(backdrop('show', '/show.jpg'));

        rerender(backdrop('season-1', '/season.jpg'));
        await act(async () => { await Promise.resolve(); });

        expect(screen.getByTestId('backdrop-art').style.opacity).toBe('0');
        expect(opacityAbove(screen.getByTestId('trailer'), container)).toEqual([]);

        await act(async () => { vi.advanceTimersByTime(320); });

        expect(screen.getByTestId('backdrop-art').style.opacity).toBe('1');
        expect(screen.getByTestId('backdrop-art').style.backgroundImage).toContain('season.jpg');
    });
});
