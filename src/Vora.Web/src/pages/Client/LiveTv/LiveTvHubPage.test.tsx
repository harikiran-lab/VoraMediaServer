import { afterEach, describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import LiveTvHubPage from './LiveTvHubPage';

const mocks = vi.hoisted(() => ({ dvr: { value: true }, canRecord: { value: true } }));

vi.mock('../../../hooks/useFeatureFlags', () => ({ useFeatureFlags: () => ({ dvr: mocks.dvr.value }) }));
vi.mock('../../../components/Player/useLivePermissions', () => ({
    useLivePermissions: () => ({ canTimeshift: true, canRecord: mocks.canRecord.value }),
}));
vi.mock('./LiveTvGuide', () => ({ default: () => <div>guide</div> }));
vi.mock('./DvrDashboard', () => ({ default: () => <div>recordings</div> }));

const renderHub = () => render(<MemoryRouter><LiveTvHubPage /></MemoryRouter>);

afterEach(() => {
    mocks.dvr.value = true;
    mocks.canRecord.value = true;
    sessionStorage.clear();
});

describe('LiveTvHubPage', () => {
    it('shows the DVR tab to a profile that may record', () => {
        renderHub();

        expect(screen.getByText('DVR')).toBeInTheDocument();
    });

    it('leaves the DVR tab out for a profile that may not record', () => {
        mocks.canRecord.value = false;

        renderHub();

        expect(screen.queryByText('DVR')).toBeNull();
        expect(screen.getByText('guide')).toBeInTheDocument();
    });

    it('opens the guide, not the saved DVR tab, once the profile may no longer record', () => {
        sessionStorage.setItem('livetv_active_tab', 'dvr');
        mocks.canRecord.value = false;

        renderHub();

        expect(screen.queryByText('recordings')).toBeNull();
        expect(screen.getByText('guide')).toBeInTheDocument();
    });

    it('leaves the DVR tab out when the server has the DVR switched off', () => {
        mocks.dvr.value = false;

        renderHub();

        expect(screen.queryByText('DVR')).toBeNull();
    });
});
