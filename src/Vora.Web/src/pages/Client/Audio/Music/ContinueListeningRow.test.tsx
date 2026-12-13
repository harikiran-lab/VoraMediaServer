import { describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import ContinueListeningRow from './ContinueListeningRow';
import type { MusicResumeItemVM } from '../../../../api/Music/musicService';

class NoopResizeObserver {
    observe() {}
    unobserve() {}
    disconnect() {}
}

const item = (overrides: Partial<MusicResumeItemVM>): MusicResumeItemVM => ({
    kind: 'Playlist', id: 'p1', title: 'Road trip', subtitle: 'Karma Police', artworkUrl: '/cover.jpg', artworkUrls: [], trackCount: 24,
    playedAt: '2026-11-19T20:00:00Z', source: 'Playlist', sourceId: 'p1', trackIndex: 2, ...overrides,
});

describe('ContinueListeningRow', () => {
    it('shows an unfinished podcast episode with its show and how far in it is, and plays it on when picked', () => {
        vi.stubGlobal('ResizeObserver', NoopResizeObserver);
        const onResume = vi.fn();
        const onOpenList = vi.fn();
        const episode = item({
            kind: 'PodcastEpisode', id: 'e1', title: 'Episode 1', subtitle: 'Hard Fork', artworkUrl: 'https://cdn.test/art.jpg', source: 'None', sourceId: null,
            podcastEpisode: {
                id: 'e1', showId: 'sh1', subscriptionId: 'sub1', showTitle: 'Hard Fork', title: 'Episode 1', artworkUrl: 'https://cdn.test/art.jpg',
                audioUrl: 'https://cdn.test/1.mp3', durationSeconds: 1000, positionSeconds: 250, isPlayed: false,
            },
        });

        const { container } = render(<ContinueListeningRow items={[episode]} onResume={onResume} onOpenList={onOpenList} onHide={vi.fn()} />);

        expect(screen.getByText('Hard Fork')).toBeInTheDocument();
        expect(container.querySelector('[style*="width: 25%"]')).not.toBeNull();
        fireEvent.click(screen.getByRole('button', { name: /Episode 1/ }));
        expect(onResume).toHaveBeenCalledWith(episode);
        expect(onOpenList).not.toHaveBeenCalled();
    });

    it('draws nothing when there is nothing to continue', () => {
        vi.stubGlobal('ResizeObserver', NoopResizeObserver);

        const { container } = render(<ContinueListeningRow items={[]} onResume={vi.fn()} onOpenList={vi.fn()} onHide={vi.fn()} />);

        expect(container).toBeEmptyDOMElement();
    });

    it('shows each queue with the song it stopped on, and starts the one that is picked', () => {
        vi.stubGlobal('ResizeObserver', NoopResizeObserver);
        const onResume = vi.fn();
        const road = item({});
        const album = item({ kind: 'Track', id: 't9', title: 'Airbag', subtitle: 'OK Computer', source: 'Album', sourceId: 'al1' });

        render(<ContinueListeningRow items={[road, album]} onResume={onResume} onOpenList={vi.fn()} onHide={vi.fn()} />);

        expect(screen.getByText('Continue Listening')).toBeInTheDocument();
        expect(screen.getByText('Karma Police')).toBeInTheDocument();
        fireEvent.click(screen.getByRole('button', { name: /Airbag/ }));

        expect(onResume).toHaveBeenCalledWith(album);
    });

    it('opens a playlist on the song it stopped on, and continues it from its play button', () => {
        vi.stubGlobal('ResizeObserver', NoopResizeObserver);
        const onResume = vi.fn();
        const onOpenList = vi.fn();
        const road = item({});
        const smart = item({ kind: 'SmartPlaylist', id: 's1', title: 'Most played', source: 'SmartPlaylist', sourceId: 's1' });

        render(<ContinueListeningRow items={[road, smart]} onResume={onResume} onOpenList={onOpenList} onHide={vi.fn()} />);
        fireEvent.click(screen.getByRole('button', { name: /^Road trip/ }));
        fireEvent.click(screen.getByRole('button', { name: /^Most played/ }));

        expect(onOpenList).toHaveBeenNthCalledWith(1, 'Playlist', 'p1');
        expect(onOpenList).toHaveBeenNthCalledWith(2, 'SmartPlaylist', 's1');
        expect(onResume).not.toHaveBeenCalled();

        fireEvent.click(screen.getByRole('button', { name: 'Continue Road trip' }));
        expect(onResume).toHaveBeenCalledWith(road);
    });

    it('hides a tile from its close button without playing it', () => {
        vi.stubGlobal('ResizeObserver', NoopResizeObserver);
        const onResume = vi.fn();
        const onHide = vi.fn();
        const road = item({});

        render(<ContinueListeningRow items={[road]} onResume={onResume} onOpenList={vi.fn()} onHide={onHide} />);
        fireEvent.click(screen.getByRole('button', { name: 'Hide from Continue Listening' }));

        expect(onHide).toHaveBeenCalledWith(road);
        expect(onResume).not.toHaveBeenCalled();
    });
});
