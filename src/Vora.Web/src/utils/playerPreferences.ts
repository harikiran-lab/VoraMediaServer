import type { RepeatMode } from '../contexts/usePlayer';
import { StorageKeys } from './storageKeys';

const read = (key: string): string | null => {
    try {
        return localStorage.getItem(key);
    } catch {
        return null;
    }
};

const write = (key: string, value: string): void => {
    try {
        localStorage.setItem(key, value);
    } catch {
        return;
    }
};

export const playerPreferences = {
    volume: (): number => {
        const saved = parseFloat(read(StorageKeys.playerVolume) ?? '');
        return saved >= 0 && saved <= 1 ? saved : 1;
    },
    saveVolume: (volume: number): void => write(StorageKeys.playerVolume, String(volume)),
    shuffle: (): boolean => read(StorageKeys.playerShuffle) === 'true',
    saveShuffle: (on: boolean): void => write(StorageKeys.playerShuffle, String(on)),
    repeatMode: (): RepeatMode => {
        const saved = read(StorageKeys.playerRepeat);
        return saved === 'all' || saved === 'one' ? saved : 'off';
    },
    saveRepeatMode: (mode: RepeatMode): void => write(StorageKeys.playerRepeat, mode),
};
