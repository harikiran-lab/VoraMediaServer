import { describe, it, expect, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { NowPlayingSeekBar } from './NowPlayingControls';

describe('NowPlayingSeekBar', () => {
    it('spans the track length', () => {
        render(<NowPlayingSeekBar currentTime={110} duration={245} onSeek={() => { }} />);

        expect(screen.getByLabelText('Playback position')).toHaveAttribute('max', '245');
        expect(screen.getByText('4:05')).toBeInTheDocument();
    });

    it('does not fill up when the length is unknown', () => {
        render(<NowPlayingSeekBar currentTime={110} duration={Infinity} onSeek={() => { }} />);

        expect(screen.getByLabelText('Playback position')).toHaveAttribute('max', '0');
    });
});

describe('NowPlayingSeekBar seeking', () => {
    it('seeks once, on release, to where the thumb was let go', () => {
        const onSeek = vi.fn();
        render(<NowPlayingSeekBar currentTime={10} duration={245} onSeek={onSeek} />);
        const bar = screen.getByLabelText('Playback position');

        fireEvent.change(bar, { target: { value: '60' } });
        fireEvent.change(bar, { target: { value: '90.5' } });
        expect(onSeek).not.toHaveBeenCalled();
        expect(screen.getByText('1:30')).toBeInTheDocument();

        fireEvent.pointerUp(bar);
        expect(onSeek).toHaveBeenCalledTimes(1);
        expect(onSeek).toHaveBeenCalledWith(90.5);
    });

    it('does not seek back when the browser reports the playing position after release', () => {
        const onSeek = vi.fn();
        const { rerender } = render(<NowPlayingSeekBar currentTime={10} duration={245} onSeek={onSeek} />);
        const bar = screen.getByLabelText('Playback position');

        fireEvent.change(bar, { target: { value: '60' } });
        fireEvent.pointerUp(bar);
        rerender(<NowPlayingSeekBar currentTime={60.4567} duration={245} onSeek={onSeek} />);

        expect(bar).toHaveValue('60.4567');
        fireEvent.blur(bar);
        expect(onSeek).toHaveBeenCalledTimes(1);
    });

    it('seeks with the arrow keys when the key is let go', () => {
        const onSeek = vi.fn();
        render(<NowPlayingSeekBar currentTime={10} duration={245} onSeek={onSeek} />);
        const bar = screen.getByLabelText('Playback position');

        fireEvent.change(bar, { target: { value: '15' } });
        fireEvent.keyUp(bar, { key: 'ArrowRight' });

        expect(onSeek).toHaveBeenCalledWith(15);
    });
});
