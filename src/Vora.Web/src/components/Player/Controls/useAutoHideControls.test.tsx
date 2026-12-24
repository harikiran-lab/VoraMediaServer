import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { act, fireEvent, render, screen } from '@testing-library/react';
import { useAutoHideControls } from './useAutoHideControls';

function Controls({ isMinimized = false }: { isMinimized?: boolean }) {
    const visible = useAutoHideControls({ isMinimized, isPlaying: true, delayMs: 1000 });
    return (
        <div>
            <span>{visible ? 'controls shown' : 'controls hidden'}</span>
            <button type="button" onPointerDown={event => event.stopPropagation()}>Skip forward</button>
        </div>
    );
}

beforeEach(() => vi.useFakeTimers());
afterEach(() => vi.useRealTimers());

it('hides the controls a while after the mouse stops', () => {
    render(<Controls />);

    fireEvent.mouseMove(window);
    act(() => { vi.advanceTimersByTime(1000); });

    expect(screen.getByText('controls hidden')).toBeInTheDocument();
});

it('brings the controls back on a key press, so an arrow-key seek shows where it landed', () => {
    render(<Controls />);
    fireEvent.mouseMove(window);
    act(() => { vi.advanceTimersByTime(1000); });

    fireEvent.keyDown(window, { key: 'ArrowRight' });

    expect(screen.getByText('controls shown')).toBeInTheDocument();
    act(() => { vi.advanceTimersByTime(1000); });
    expect(screen.getByText('controls hidden')).toBeInTheDocument();
});

it('keeps the controls up while Skip forward is clicked again and again without moving the mouse', () => {
    render(<Controls />);
    fireEvent.mouseMove(window);
    const skip = screen.getByRole('button', { name: 'Skip forward' });

    for (let press = 0; press < 5; press++) {
        act(() => { vi.advanceTimersByTime(800); });
        fireEvent.pointerDown(skip);
        fireEvent.click(skip);
    }

    expect(screen.getByText('controls shown')).toBeInTheDocument();
    act(() => { vi.advanceTimersByTime(1000); });
    expect(screen.getByText('controls hidden')).toBeInTheDocument();
});

it('brings hidden controls back on a tap', () => {
    render(<Controls />);
    fireEvent.mouseMove(window);
    act(() => { vi.advanceTimersByTime(1000); });

    fireEvent.pointerDown(document.body);

    expect(screen.getByText('controls shown')).toBeInTheDocument();
});
