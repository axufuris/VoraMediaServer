import { usePlayer, usePlayerTime } from '../../contexts/usePlayer';
import { usePlayerKeySteps } from '../../hooks/usePlayerKeySteps';
import { useEffect, useState, useRef, useMemo } from 'react';
import type Hls from 'hls.js';
import { loadHls } from '../../utils/loadHls';
import { type IptvChannelVM } from '../../api/Iptv/iptvAdminService';
import { iptvClientService, type IptvProgramDto } from '../../api/Iptv/iptvClientService';
import { dvrService, type IptvRecordingSessionVM } from '../../api/Iptv/dvrService';
import { timeshiftService } from '../../api/Iptv/timeshiftService';
import { passthroughService } from '../../api/Iptv/passthroughService';
import { liveVideoLimits } from '../../utils/liveVideoLimits';
import { serverVault } from '../../utils/serverVault';
import { StorageKeys } from '../../utils/storageKeys';
import { profileIdForServer, userIdForServer } from '../../api/client';
import LiveTvGuide from '../../pages/Client/LiveTv/LiveTvGuide';
import { parseGuidePrefs } from '../../pages/Client/LiveTv/hooks/useGuideData';
import { setChannelFavorite } from '../../pages/Client/LiveTv/hooks/channelFavorites';
import { profileDeviceSettingsService } from '../../api/Users/profileDeviceSettingsService';
import { useSignalREvent } from '../../hooks/useSignalREvent';
import { useAutoHideControls } from './Controls/useAutoHideControls';
import { useFullscreen } from './Controls/useFullscreen';
import { usePlayerKeyboard } from './Controls/usePlayerKeyboard';
import { useHeldSeek } from './Controls/useHeldSeek';
import { useEscapeToClose } from './Controls/useEscapeToClose';
import PlayerKeyIndicator from './Controls/PlayerKeyIndicator';
import { PlayPauseButton, SkipButton, VolumeControl, FullscreenButton, MaximizeButton, CloseButton } from './Controls/PlayerButtons';
import LiveTvInfoPanel from './Panels/LiveTvInfoPanel';
import LiveTvRecordModal from './Panels/LiveTvRecordModal';
import { useCallback } from 'react';
import { useDialog } from '../../dialogs';
import { useLivePermissions } from './useLivePermissions';
import { useEmbeddedCaptionTracks } from './useEmbeddedCaptionTracks';
import { parseServerDate, serverTimeMs } from '../../utils/serverTime';
import { secureImageUrl } from '../../utils/secureImageUrl';
import { liveStartRefusal } from '../../utils/liveStartError';
import { useIsPhone } from '../../hooks/useIsPhone';

export default function LiveTvPlayer() {
    const dialog = useDialog();
    const { currentMedia, isPlaying, isMinimized, volume, togglePlayPause, setMinimized, closePlayer, setVolume, videoRef, playMedia, seek, skipForward, skipBackward, playIfWanted } = usePlayer();
    const { currentTime, duration } = usePlayerTime();
    const skips = usePlayerKeySteps(currentMedia?.serverId);
    const isPhone = useIsPhone();
    const timeshiftBar = useHeldSeek({ mediaKey: currentMedia?.id ?? '', currentTime, max: duration || 100, onSeek: seek });

    const { canTimeshift, canRecord } = useLivePermissions();

    const playerContainerRef = useRef<HTMLDivElement>(null);
    const fullPlayPauseRef = useRef<HTMLButtonElement>(null);
    const focusPlayOnExpandRef = useRef(false);
    const [showInfo, setShowInfo] = useState(false);
    const [showOverlayGuide, setShowOverlayGuide] = useState(false);
    const [hoveredGuideItem, setHoveredGuideItem] = useState<{ channel: IptvChannelVM, program: IptvProgramDto | null } | null>(null);

    const [isVideoLoading, setIsVideoLoading] = useState(true);
    const [ccAvailable, setCcAvailable] = useState(false);
    const [ccEnabled, setCcEnabled] = useState(false);
    const [pictureSize, setPictureSize] = useState<{ width: number; height: number } | null>(null);
    const ccEnabledRef = useRef(ccEnabled);
    const [channels, setChannels] = useState<IptvChannelVM[]>([]);
    const [guideData, setGuideData] = useState<Record<string, IptvProgramDto[]>>({});
    const [recordingSessions, setRecordingSessions] = useState<IptvRecordingSessionVM[]>([]); // <-- NEW
    const [showRecordModal, setShowRecordModal] = useState(false);
    const [recordRetention, setRecordRetention] = useState(0);
    // The profile's TV favourites (external channel ids), for the heart.
    const [favoriteChannels, setFavoriteChannels] = useState<string[]>([]);
    const [savingFavorite, setSavingFavorite] = useState(false);
    const lastFavoriteSaveAt = useRef(0);

    useEffect(() => { ccEnabledRef.current = ccEnabled; }, [ccEnabled]);

    useEffect(() => {
        if (currentMedia?.playbackContextType !== 'LiveTv') return;

        const loadChannelsAndGuide = async () => {
            try {
                const activeServer = serverVault.getActiveServer();
                if (!activeServer) return;

                const activeProfileId = profileIdForServer(activeServer.id) ?? activeServer.profileId;
                const userId = userIdForServer(activeServer.id) || activeProfileId;
                const deviceId = localStorage.getItem(StorageKeys.deviceId) || 'unknown';

                const allProviders = await iptvClientService.getPlaylists(userId, activeProfileId, activeServer.id);
                let enabledProviderIds: string[] = [];
                let hasSavedSettings = false;
                const savedIptv = localStorage.getItem(StorageKeys.iptvPrefs(activeProfileId, deviceId));

                if (savedIptv && savedIptv !== "[]" && savedIptv !== "") {
                    hasSavedSettings = true;
                    const raw = JSON.parse(savedIptv);
                    enabledProviderIds = Array.isArray(raw) ? raw : raw.enabledProviders || [];
                    enabledProviderIds = enabledProviderIds.filter((id: string) => allProviders.some(p => p.id === id));
                }

                if (!hasSavedSettings && enabledProviderIds.length === 0 && allProviders.length > 0) {
                    enabledProviderIds = allProviders.map(p => p.id);
                }

                const activeChannels = allProviders.filter(p => enabledProviderIds.includes(p.id)).flatMap(p => p.channels || []);
                setChannels(activeChannels);

                // Favourites belong to the profile: the server's list, else this
                // device's last copy.
                profileDeviceSettingsService.getIptvPrefs(activeProfileId, deviceId, activeServer.id)
                    .then(json => setFavoriteChannels(parseGuidePrefs(json)?.favoriteChannels ?? []))
                    .catch(() => setFavoriteChannels(parseGuidePrefs(savedIptv)?.favoriteChannels ?? []));

                const now = new Date();
                const start = new Date(now.getTime() - 2 * 60 * 60 * 1000);
                const end = new Date(now.getTime() + 4 * 60 * 60 * 1000);

                const channelIds = activeChannels.map(c => c.externalChannelId);
                const guide = await iptvClientService.getGuide(userId, activeProfileId, channelIds, start.toISOString(), end.toISOString(), activeServer.id);

                try {
                    const sessions = await dvrService.getRecordingSessions(activeProfileId, activeServer.id);
                    setRecordingSessions(sessions);
                } catch (e) { console.error(e); }

                const normalizedGuide: Record<string, IptvProgramDto[]> = {};
                for (const [key, value] of Object.entries(guide)) normalizedGuide[key.toLowerCase()] = value;

                setGuideData(normalizedGuide);
            } catch (error) {
                console.error("Failed to load channel data for player", error);
            }
        };
        loadChannelsAndGuide();
    }, [currentMedia?.playbackContextType]);

    useSignalREvent("DvrSessionsUpdated", useCallback(() => {
        const fetchFreshSessions = async () => {
            try {
                const activeServer = serverVault.getActiveServer();
                if (!activeServer) return;

                const activeProfileId = profileIdForServer(activeServer.id) ?? activeServer.profileId;

                const sessions = await dvrService.getRecordingSessions(activeProfileId, activeServer.id);
                setRecordingSessions(sessions);
            } catch (e) {
                console.error("SignalR: Failed to refresh DVR sessions", e);
            }
        };
        fetchFreshSessions();
    }, []));

    useEffect(() => {
        const video = videoRef.current;
        if (!video || !currentMedia?.id) return;

        let hls: Hls | null = null;
        let isMounted = true;
        const loadTimer = setTimeout(() => setIsVideoLoading(true), 0);

        const attachDirectStream = async () => {
            const activeServer = serverVault.getActiveServer();
            let passthroughUrl: string;
            try {
                const data = await passthroughService.startPassthrough(currentMedia.id, activeServer?.id, liveVideoLimits());
                if (!isMounted) return;
                passthroughUrl = `${import.meta.env.VITE_API_URL || ''}${data.url}`;
            } catch (err) {
                if (!isMounted) return;
                setIsVideoLoading(false);
                const status = (err as { response?: { status?: number } }).response?.status;
                const refusal = liveStartRefusal(err);
                if (status === 409) {
                    await dialog.alert("All available tuners for this playlist are in use. Try again once another stream stops.");
                } else if (refusal) {
                    await dialog.alert(refusal);
                } else {
                    console.error("Failed to start IPTV passthrough:", err);
                }
                return;
            }

            const HlsClass = await loadHls();
            if (!isMounted) return;

            if (HlsClass.isSupported()) {
                hls = new HlsClass();
                hls.loadSource(passthroughUrl);
                hls.attachMedia(video);
                hls.on(HlsClass.Events.MANIFEST_PARSED, () => {
                    if (isMounted) {
                        playIfWanted(video);
                        setIsVideoLoading(false);
                    }
                });
                hls.on(HlsClass.Events.SUBTITLE_TRACKS_UPDATED, (_, data) => {
                    setCcAvailable(data.subtitleTracks.length > 0);
                });
            } else if (video.canPlayType('application/vnd.apple.mpegurl')) {
                video.src = passthroughUrl;
                playIfWanted(video);
                setIsVideoLoading(false);
            }
        };

        const initializeStream = async () => {
            if (!canTimeshift) {
                await attachDirectStream();
                return;
            }

            try {
                const activeServer = serverVault.getActiveServer();
                const data = await timeshiftService.startTimeshift(currentMedia.id, activeServer?.id, liveVideoLimits());
                if (!isMounted) return;

                const finalUrl = `${import.meta.env.VITE_API_URL || ''}${data.url}`;

                const HlsClass = await loadHls();
                if (!isMounted) return;

                if (HlsClass.isSupported()) {
                    hls = new HlsClass({
                        enableWorker: true,
                        lowLatencyMode: false,
                        liveSyncDurationCount: 3,
                        manifestLoadingMaxRetry: 3,
                        fragLoadingMaxRetry: 3
                    });

                    hls.loadSource(finalUrl);
                    hls.attachMedia(video);

                    hls.on(HlsClass.Events.MANIFEST_PARSED, () => {
                        if (isMounted) {
                            playIfWanted(video);
                            setIsVideoLoading(false);
                        }
                    });

                    hls.on(HlsClass.Events.SUBTITLE_TRACKS_UPDATED, (_, data) => {
                        setCcAvailable(data.subtitleTracks.length > 0);
                    });

                    hls.on(HlsClass.Events.ERROR, (_, data) => {
                        if (data.fatal) {
                            console.error("Fatal Stream Error:", data);
                            hls?.destroy();
                            setIsVideoLoading(false);
                        }
                    });
                } else if (video.canPlayType('application/vnd.apple.mpegurl')) {
                    video.src = finalUrl;
                    playIfWanted(video);
                    setIsVideoLoading(false);
                }
            } catch (err) {
                if (!isMounted) return;
                console.error("Timeshift failed, falling back to passthrough:", err);
                await attachDirectStream();
            }
        };

        initializeStream();

        const pingInterval = canTimeshift ? setInterval(() => {
            const activeServer = serverVault.getActiveServer();
            timeshiftService.pingTimeshift(activeServer?.id).catch(() => { });
        }, 30000) : null;

        return () => {
            isMounted = false;
            if (pingInterval) clearInterval(pingInterval);
            clearTimeout(loadTimer);
            if (hls) hls.destroy();

            video.removeAttribute('src');
            video.load();

            if (canTimeshift) {
                const activeServer = serverVault.getActiveServer();
                timeshiftService.stopTimeshift(activeServer?.id).catch(() => { });
            }
        };
    }, [currentMedia?.id, currentMedia?.streamUrl, videoRef, canTimeshift, dialog, playIfWanted]);

    useEffect(() => {
        if (!canTimeshift || !currentMedia?.id) return;
        const handlePageHide = () => {
            const activeServer = serverVault.getActiveServer();
            timeshiftService.stopTimeshiftBeacon(activeServer?.id);
        };
        window.addEventListener('pagehide', handlePageHide);
        return () => window.removeEventListener('pagehide', handlePageHide);
    }, [canTimeshift, currentMedia?.id]);

    // Another device (or the guide) changed this profile's favourites. The
    // echo of the heart's own save is skipped, as the guide does.
    useSignalREvent('ChannelFavoritesUpdated', useCallback((eventProfileId: string) => {
        const activeServer = serverVault.getActiveServer();
        if (!activeServer) return;
        const profileId = profileIdForServer(activeServer.id) ?? activeServer.profileId;
        if (eventProfileId.toLowerCase() !== profileId.toLowerCase()) return;
        if (Date.now() - lastFavoriteSaveAt.current < 2000) return;
        const deviceId = localStorage.getItem(StorageKeys.deviceId) || 'unknown';
        profileDeviceSettingsService.getIptvPrefs(profileId, deviceId, activeServer.id)
            .then(json => { const fresh = parseGuidePrefs(json); if (fresh) setFavoriteChannels(fresh.favoriteChannels); })
            .catch(console.error);
    }, []));

    const handleChannelChange = (direction: 'next' | 'prev') => {
        if (!channels.length || !currentMedia) return;
        const currentIndex = channels.findIndex(c => c.id === currentMedia.id);
        if (currentIndex === -1) return;

        let newIndex = direction === 'next' ? currentIndex + 1 : currentIndex - 1;
        if (newIndex >= channels.length) newIndex = 0;
        if (newIndex < 0) newIndex = channels.length - 1;

        const nextChannel = channels[newIndex];
        setIsVideoLoading(true);
        playMedia({
            ...currentMedia, id: nextChannel.id, title: nextChannel.name, subtitle: 'Live TV',
            posterUrl: secureImageUrl(nextChannel.logoUrl), streamUrl: nextChannel.streamUrl,
        });
    };

    const embeddedCaptions = useEmbeddedCaptionTracks(videoRef);

    useEffect(() => {
        const video = videoRef.current;
        if (!video) return;
        const tracks = video.textTracks;
        const desired: TextTrackMode = ccEnabled ? 'showing' : 'hidden';

        const enforce = () => {
            for (let i = 0; i < tracks.length; i++) {
                const t = tracks[i];
                if ((t.kind === 'captions' || t.kind === 'subtitles') && t.mode !== desired) {
                    t.mode = desired;
                }
            }
        };

        enforce();
        tracks.addEventListener('addtrack', enforce);
        tracks.addEventListener('change', enforce);
        return () => {
            tracks.removeEventListener('addtrack', enforce);
            tracks.removeEventListener('change', enforce);
        };
    }, [ccEnabled, currentMedia?.id, videoRef]);

    const showControls = useAutoHideControls({
        isMinimized,
        isPlaying,
        keepVisibleWhen: showInfo || showOverlayGuide
    });

    const keyIndicator = usePlayerKeyboard({
        enabled: !!currentMedia && !isMinimized && !showOverlayGuide && !showInfo && !showRecordModal,
        canSeek: canTimeshift,
        volume,
        isPlaying,
        onPlayPause: togglePlayPause,
        onSkipForward: skipForward,
        onSkipBackward: skipBackward,
        onVolume: setVolume,
        serverId: currentMedia?.serverId,
    });

    const closeOverlayGuide = useCallback(() => {
        setShowOverlayGuide(false);
        setHoveredGuideItem(null);
    }, []);

    useEscapeToClose(showOverlayGuide && !isMinimized, closeOverlayGuide);

    const toggleCc = () => {
        setCcEnabled(prev => !prev);
    };

    const formatTime = (dateStr: string) => {
        if (!dateStr) return '';
        const date = (parseServerDate(dateStr) ?? new Date(0));
        return date.toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' });
    };

    const currentChannel = useMemo(() => channels.find(c => c.id === currentMedia?.id), [channels, currentMedia?.id]);
    const isFavorite = !!currentChannel && favoriteChannels.includes(currentChannel.externalChannelId);

    // The heart: shows the change at once, saves it on top of the server's
    // current prefs, and puts it back when the save fails.
    const toggleFavorite = async () => {
        const activeServer = serverVault.getActiveServer();
        if (!currentChannel || !activeServer || savingFavorite) return;
        const externalId = currentChannel.externalChannelId;
        const on = !favoriteChannels.includes(externalId);
        const before = favoriteChannels;
        setFavoriteChannels(on ? [...before.filter(id => id !== externalId), externalId] : before.filter(id => id !== externalId));
        setSavingFavorite(true);
        lastFavoriteSaveAt.current = Date.now();
        try {
            const profileId = profileIdForServer(activeServer.id) ?? activeServer.profileId;
            const deviceId = localStorage.getItem(StorageKeys.deviceId) || 'unknown';
            setFavoriteChannels(await setChannelFavorite(profileId, deviceId, externalId, on, activeServer.id));
        } catch (error) {
            console.error('Failed to save the favourite', error);
            setFavoriteChannels(before);
        } finally {
            setSavingFavorite(false);
        }
    };

    const activeProgram = useMemo(() => {
        const internalNow = new Date();
        const rawPrograms = currentChannel ? guideData[(currentChannel.externalChannelId || '').toLowerCase()] || [] : [];
        return rawPrograms.find(p => {
            const s = (parseServerDate(p.startTime) ?? new Date(0));
            const e = (parseServerDate(p.endTime) ?? new Date(0));
            return s <= internalNow && e > internalNow;
        });
    }, [currentChannel, guideData]);

    const displayChannel = hoveredGuideItem ? hoveredGuideItem.channel : currentChannel;
    const displayProgram = hoveredGuideItem ? hoveredGuideItem.program : activeProgram;

    const isActivelyRecording = useMemo(() => {
        if (!activeProgram || !currentChannel) return false;
        return recordingSessions.some(s => {
            if (s.status !== 'Pending' && s.status !== 'Recording') return false;

            if (s.externalProgramId && s.externalProgramId === activeProgram.id) return true;

            if (s.title !== activeProgram.title || s.schedule?.channel?.name !== currentChannel.name) return false;

            const sStart = serverTimeMs(s.startTime);
            const sEnd = serverTimeMs(s.endTime);
            const pStart = serverTimeMs(activeProgram.startTime);
            const pEnd = serverTimeMs(activeProgram.endTime);

            const overlapStart = Math.max(sStart, pStart);
            const overlapEnd = Math.min(sEnd, pEnd);

            return (overlapEnd - overlapStart) > 360000;
        });
    }, [activeProgram, currentChannel, recordingSessions]);

    const toggleFullScreen = useFullscreen(playerContainerRef);

    const expandFromMiniBar = () => {
        focusPlayOnExpandRef.current = true;
        setMinimized(false);
    };

    useEffect(() => {
        if (isMinimized || !focusPlayOnExpandRef.current) return;
        focusPlayOnExpandRef.current = false;
        (fullPlayPauseRef.current ?? playerContainerRef.current)?.focus({ preventScroll: true });
    }, [isMinimized]);

    if (!currentMedia) return null;

    return (
        <div
            ref={playerContainerRef}
            tabIndex={-1}
            data-vora-player=""
            data-vora-full-player={isMinimized ? undefined : ''}
            className={`focus-visible:outline-none! transition-all duration-300 ease-in-out ${isMinimized ? 'fixed bottom-0 left-0 right-0 z-[99999] flex h-24 flex-col vora-glass' : 'fixed inset-0 z-[99999]'}`}
            style={isMinimized
                ? { borderTop: '1px solid var(--vora-border-subtle)' }
                : { background: 'var(--vora-bg-canvas)' }}
        >

            <div
                className={`isolate overflow-hidden bg-[var(--vora-bg-canvas)] transition-all duration-500 ease-in-out [contain:layout_paint]
                    ${isMinimized ? 'absolute bottom-4 left-6 z-20 h-16 w-16 rounded-md shadow-[var(--vora-shadow-lg)] max-md:left-3'
                        : showOverlayGuide ? 'absolute left-0 top-0 z-[9001] h-[40vh] w-1/2 lg:w-[40%]'
                            : 'absolute left-0 top-0 z-0 h-[100vh] w-full'}`}
            >
                <video
                    key={currentMedia.sessionId || currentMedia.id}
                    ref={videoRef}
                    playsInline
                    onWaiting={() => setIsVideoLoading(true)}
                    onLoadedMetadata={e => setPictureSize({ width: e.currentTarget.videoWidth, height: e.currentTarget.videoHeight })}
                    onPlaying={e => { setIsVideoLoading(false); setPictureSize({ width: e.currentTarget.videoWidth, height: e.currentTarget.videoHeight }); }}
                    onCanPlay={() => setIsVideoLoading(false)}
                    className={`h-full w-full ${isMinimized ? 'object-cover' : 'object-contain'}`}
                />
            </div>

            {isMinimized && (
                <button
                    type="button"
                    onClick={expandFromMiniBar}
                    onMouseDown={isPhone ? undefined : event => event.preventDefault()}
                    tabIndex={isPhone ? undefined : -1}
                    aria-hidden={isPhone ? undefined : true}
                    title="Expand player"
                    aria-label="Expand player"
                    className="absolute bottom-4 left-6 z-30 h-16 w-16 cursor-pointer rounded-md p-0 hover:ring-2 hover:ring-[var(--vora-accent-500)] max-md:left-3"
                />
            )}

            {isVideoLoading && !isMinimized && (
                <div className={`pointer-events-none absolute z-[9003] flex items-center justify-center transition-all duration-500 ease-in-out
                    ${showOverlayGuide ? 'left-0 top-0 h-[40vh] w-1/2 lg:w-[40%]' : 'inset-0'}`}
                    style={{ background: 'color-mix(in srgb, var(--vora-bg-canvas) 60%, transparent)' }}>
                    <svg className="h-12 w-12 animate-spin drop-shadow-[0_4px_4px_color-mix(in_srgb,var(--vora-bg-canvas)_70%,transparent)]" style={{ color: 'var(--vora-accent-500)' }} xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24">
                        <circle className="opacity-25" cx="12" cy="12" r="10" stroke="currentColor" strokeWidth="4"></circle>
                        <path className="opacity-75" fill="currentColor" d="M4 12a8 8 0 018-8V0C5.373 0 0 5.373 0 12h4zm2 5.291A7.962 7.962 0 014 12H0c0 3.042 1.135 5.824 3 7.938l3-2.647z"></path>
                    </svg>
                </div>
            )}

            {isMinimized && (
                <div className="z-10 flex h-full w-full flex-1 items-center justify-between px-6 max-md:gap-2 max-md:px-3">
                    <div className="flex w-1/4 items-center gap-4 pl-24 max-md:w-auto max-md:min-w-0 max-md:flex-1 max-md:pl-[4.75rem]">
                        <div className="flex flex-col overflow-hidden">
                            <span
                                className="cursor-pointer truncate font-semibold hover:underline"
                                onClick={expandFromMiniBar}
                                style={{ color: 'var(--vora-text-primary)' }}
                            >
                                {currentMedia.title}
                            </span>
                            <span className="truncate text-sm" style={{ color: 'var(--vora-text-muted)' }}>
                                {activeProgram?.title || currentMedia.subtitle}
                            </span>
                        </div>
                    </div>

                    <div className="flex max-w-2xl flex-1 flex-col items-center justify-center px-8 max-md:flex-none max-md:px-0">
                        <div className="mb-2 flex items-center gap-4 max-md:mb-0 max-md:gap-3">
                            <button
                                type="button"
                                onClick={() => handleChannelChange('prev')}
                                title="Previous channel"
                                className="vora-icon-button vora-focus-fill cursor-pointer rounded-full p-1.5 text-[var(--vora-text-muted)] transition-colors max-md:hidden"
                            >
                                <svg className="h-5 w-5 fill-current" viewBox="0 0 24 24"><path d="M6 6h2v12H6zm3.5 6l8.5 6V6z" /></svg>
                            </button>
                            {canTimeshift && <div className="contents max-md:hidden"><SkipButton seconds={skips.backSeconds} direction="back" size="sm" onClick={() => skipBackward(skips.backSeconds)} /></div>}
                            <PlayPauseButton isPlaying={isPlaying} onClick={togglePlayPause} size="sm" />
                            {canTimeshift && <div className="contents max-md:hidden"><SkipButton seconds={skips.forwardSeconds} direction="forward" size="sm" onClick={() => skipForward(skips.forwardSeconds)} /></div>}
                            <button
                                type="button"
                                onClick={() => handleChannelChange('next')}
                                title="Next channel"
                                className="vora-icon-button vora-focus-fill cursor-pointer rounded-full p-1.5 text-[var(--vora-text-muted)] transition-colors max-md:hidden"
                            >
                                <svg className="h-5 w-5 fill-current" viewBox="0 0 24 24"><path d="M6 18l8.5-6L6 6v12zM16 6v12h2V6h-2z" /></svg>
                            </button>
                        </div>
                        <div className="flex items-center gap-2 max-md:hidden">
                            <span className="h-2 w-2 animate-pulse rounded-full" style={{ background: 'var(--vora-danger-500)' }} />
                            <span className="text-xs font-bold uppercase tracking-widest" style={{ color: 'var(--vora-danger-text)' }}>Live</span>

                            {isActivelyRecording && (
                                <span
                                    className="ml-2 rounded px-1.5 py-0.5 text-[10px] font-bold uppercase tracking-wider"
                                    style={{ background: 'var(--vora-danger-soft)', border: '1px solid var(--vora-danger-500)', color: 'var(--vora-danger-text)' }}
                                >
                                    Recording
                                </span>
                            )}
                        </div>
                    </div>

                    <div className="flex w-1/4 items-center justify-end gap-4 max-md:w-auto max-md:gap-1">
                        <div className="contents max-md:hidden">
                            <MaximizeButton onClick={expandFromMiniBar} />
                        </div>
                        <CloseButton onClick={closePlayer} />
                    </div>
                </div>
            )}

            {!isMinimized && !showOverlayGuide && (
                <div
                    className={`absolute inset-0 z-30 flex flex-col justify-between transition-opacity duration-500 ${showControls || showInfo ? 'opacity-100' : 'pointer-events-none opacity-0'}`}
                    style={{
                        background: showControls || showInfo
                            ? 'linear-gradient(180deg, color-mix(in srgb, var(--vora-bg-canvas) 70%, transparent) 0%, transparent 18%, transparent 70%, color-mix(in srgb, var(--vora-bg-canvas) 85%, transparent) 100%)'
                            : 'transparent',
                    }}
                >

                    <div className="pointer-events-auto flex items-start justify-between p-8 max-md:gap-3 max-md:p-4">
                        <button
                            type="button"
                            onClick={closePlayer}
                            aria-label="Close player"
                            className="vora-icon-button vora-focus-fill flex h-12 w-12 cursor-pointer items-center justify-center rounded-full border border-[color-mix(in_srgb,var(--vora-text-primary)_16%,transparent)] bg-[color-mix(in_srgb,var(--vora-bg-canvas)_55%,transparent)] text-[var(--vora-text-primary)] backdrop-blur-md transition-colors max-md:h-10 max-md:w-10 max-md:shrink-0"
                        >
                            <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2"><path d="M19 12H5M12 19l-7-7 7-7" /></svg>
                        </button>

                        <div className="flex flex-col items-center text-center">
                            <h1 className="m-0 text-2xl font-semibold drop-shadow-[0_4px_4px_color-mix(in_srgb,var(--vora-bg-canvas)_70%,transparent)] max-md:text-lg" style={{ color: 'var(--vora-text-primary)', letterSpacing: '-0.01em' }}>
                                {currentChannel?.channelNumber && (
                                    <span className="mr-2 font-medium tabular-nums" style={{ color: 'color-mix(in srgb, var(--vora-text-primary) 70%, transparent)' }}>{currentChannel.channelNumber}</span>
                                )}
                                {currentMedia.title}
                            </h1>
                            <p className="m-0 mt-1 text-lg drop-shadow-[0_3px_3px_color-mix(in_srgb,var(--vora-bg-canvas)_60%,transparent)] max-md:text-base" style={{ color: 'color-mix(in srgb, var(--vora-text-primary) 82%, transparent)' }}>{activeProgram?.title || currentMedia.subtitle}</p>
                            <div className="mt-2 inline-flex items-center gap-2">
                                <span className="h-1.5 w-1.5 animate-pulse rounded-full" style={{ background: 'var(--vora-danger-500)' }} />
                                <span className="text-[11px] font-bold uppercase tracking-widest" style={{ color: 'var(--vora-danger-text)' }}>Live</span>
                            </div>
                        </div>

                        <button
                            type="button"
                            onClick={() => setMinimized(true)}
                            aria-label="Minimize to mini-player"
                            title="Minimize to mini-player"
                            className="vora-icon-button vora-focus-fill flex h-12 w-12 cursor-pointer items-center justify-center rounded-full border border-[color-mix(in_srgb,var(--vora-text-primary)_16%,transparent)] bg-[color-mix(in_srgb,var(--vora-bg-canvas)_55%,transparent)] text-[var(--vora-text-primary)] backdrop-blur-md transition-colors max-md:h-10 max-md:w-10 max-md:shrink-0"
                        >
                            <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2"><polyline points="6 9 12 15 18 9" /></svg>
                        </button>
                    </div>

                    {/* BOTTOM CONTROLS & SCRUBBER */}
                    <div className="relative w-full pointer-events-auto">

                        <div className="mx-auto flex w-full max-w-screen-2xl items-center justify-between p-8 pb-12 max-md:flex-wrap max-md:gap-y-4 max-md:px-4 max-md:pt-4 max-md:pb-6" style={{ color: 'var(--vora-text-primary)' }}>
                            <div className="flex w-1/3 items-center gap-6 max-md:hidden"></div>

                            <div className="flex w-1/3 items-center justify-center gap-6 max-md:w-full max-md:gap-4">
                                <button
                                    type="button"
                                    onClick={() => handleChannelChange('prev')}
                                    title="Previous channel"
                                    className="vora-icon-button vora-focus-fill cursor-pointer rounded-full p-2 transition-colors"
                                >
                                    <svg className="h-8 w-8 fill-current" viewBox="0 0 24 24"><path d="M6 6h2v12H6zm3.5 6l8.5 6V6z" /></svg>
                                </button>
                                {canTimeshift && <SkipButton seconds={skips.backSeconds} direction="back" onClick={() => skipBackward(skips.backSeconds)} />}
                                <PlayPauseButton isPlaying={isPlaying} onClick={togglePlayPause} buttonRef={fullPlayPauseRef} />
                                {canTimeshift && <SkipButton seconds={skips.forwardSeconds} direction="forward" onClick={() => skipForward(skips.forwardSeconds)} />}
                                <button
                                    type="button"
                                    onClick={() => handleChannelChange('next')}
                                    title="Next channel"
                                    className="vora-icon-button vora-focus-fill cursor-pointer rounded-full p-2 transition-colors"
                                >
                                    <svg className="h-8 w-8 fill-current" viewBox="0 0 24 24"><path d="M6 18l8.5-6L6 6v12zM16 6v12h2V6h-2z" /></svg>
                                </button>
                            </div>

                            <div className="flex w-1/3 items-center justify-end gap-3 max-md:w-full max-md:flex-wrap max-md:justify-center">
                                {currentChannel && (
                                    <button
                                        type="button"
                                        onClick={toggleFavorite}
                                        disabled={savingFavorite}
                                        aria-label={isFavorite ? 'Remove from favorites' : 'Add to favorites'}
                                        aria-pressed={isFavorite}
                                        title={isFavorite ? 'Remove from favorites' : 'Add to favorites'}
                                        className={`vora-icon-button vora-focus-fill inline-flex cursor-pointer items-center justify-center rounded-md border border-[color-mix(in_srgb,var(--vora-text-primary)_18%,transparent)] bg-[color-mix(in_srgb,var(--vora-bg-canvas)_72%,transparent)] px-2.5 py-1.5 backdrop-blur-md transition-colors disabled:cursor-default ${isFavorite ? 'text-[var(--vora-accent-500)]' : 'text-[var(--vora-text-primary)]'}`}
                                    >
                                        <svg width="16" height="16" viewBox="0 0 24 24" fill={isFavorite ? 'currentColor' : 'none'} stroke="currentColor" strokeWidth="2" strokeLinejoin="round" aria-hidden="true"><path d="M12 21.35l-1.45-1.32C5.4 15.36 2 12.28 2 8.5 2 5.42 4.42 3 7.5 3c1.74 0 3.41.81 4.5 2.09C13.09 3.81 14.76 3 16.5 3 19.58 3 22 5.42 22 8.5c0 3.78-3.4 6.86-8.55 11.54z" /></svg>
                                    </button>
                                )}
                                {canRecord && isActivelyRecording ? (
                                    <div
                                        className="inline-flex cursor-default items-center gap-1.5 rounded-md px-3 py-1.5 text-xs font-bold uppercase tracking-wider backdrop-blur-md"
                                        style={{
                                            background: 'var(--vora-danger-soft)',
                                            border: '1px solid var(--vora-danger-500)',
                                            color: 'var(--vora-danger-text)',
                                        }}
                                    >
                                        <span className="h-1.5 w-1.5 animate-pulse rounded-full" style={{ background: 'var(--vora-danger-500)' }} />
                                        Recording
                                    </div>
                                ) : canRecord && activeProgram ? (
                                    <button
                                        type="button"
                                        onClick={() => setShowRecordModal(true)}
                                        className="vora-icon-button vora-focus-fill inline-flex cursor-pointer items-center gap-1.5 rounded-md border border-[color-mix(in_srgb,var(--vora-text-primary)_18%,transparent)] bg-[color-mix(in_srgb,var(--vora-bg-canvas)_72%,transparent)] px-3 py-1.5 text-xs font-semibold text-[var(--vora-text-primary)] backdrop-blur-md transition-colors"
                                    >
                                        <span className="h-2 w-2 rounded-full" style={{ background: 'var(--vora-danger-500)' }} />
                                        Record
                                    </button>
                                ) : null}

                                {(ccAvailable || embeddedCaptions) && (
                                    <button
                                        type="button"
                                        onClick={toggleCc}
                                        aria-pressed={ccEnabled}
                                        title="Closed captions"
                                        className={`vora-focus-fill inline-flex cursor-pointer items-center justify-center rounded-md border px-2.5 py-1 text-xs font-bold transition-colors backdrop-blur-md ${ccEnabled
                                            ? 'border-[var(--vora-accent-soft-hover)] bg-[var(--vora-accent-soft)] text-[var(--vora-accent-text)] underline decoration-2 underline-offset-4'
                                            : 'border-[color-mix(in_srgb,var(--vora-text-primary)_18%,transparent)] bg-[color-mix(in_srgb,var(--vora-bg-canvas)_72%,transparent)] text-[var(--vora-text-primary)]'}`}
                                    >
                                        CC
                                    </button>
                                )}

                                <button
                                    type="button"
                                    onClick={() => setShowOverlayGuide(true)}
                                    className="vora-icon-button vora-focus-fill inline-flex cursor-pointer items-center gap-1.5 rounded-md border border-[color-mix(in_srgb,var(--vora-text-primary)_18%,transparent)] bg-[color-mix(in_srgb,var(--vora-bg-canvas)_72%,transparent)] px-3 py-1.5 text-sm font-semibold text-[var(--vora-text-primary)] backdrop-blur-md transition-colors"
                                >
                                    <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2"><path d="M4 6h16M4 10h16M4 14h16M4 18h16" /></svg>
                                    Guide
                                </button>

                                <button
                                    type="button"
                                    onClick={() => setShowInfo(!showInfo)}
                                    aria-label="Info"
                                    aria-pressed={showInfo}
                                    className={`vora-icon-button vora-focus-fill cursor-pointer rounded-full p-2 transition-colors ${showInfo ? 'text-[var(--vora-accent-text)]' : 'text-[var(--vora-text-primary)]'}`}
                                >
                                    <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75"><circle cx="12" cy="12" r="10" /><line x1="12" y1="16" x2="12" y2="12" /><line x1="12" y1="8" x2="12.01" y2="8" /></svg>
                                </button>

                                <div className="contents max-md:hidden">
                                    <VolumeControl value={volume} onChange={setVolume} />
                                </div>

                                <FullscreenButton onClick={toggleFullScreen} />
                            </div>
                        </div>

                        {canTimeshift && (
                            <div
                                className="group absolute bottom-0 left-0 right-0 h-1.5 cursor-pointer"
                                style={{ background: 'color-mix(in srgb, var(--vora-text-primary) 14%, transparent)' }}
                            >
                                <div className="relative h-full" style={{ width: `${(timeshiftBar.position / (duration || 1)) * 100}%`, background: 'var(--vora-accent-500)' }}>
                                    <div className="absolute right-0 top-1/2 h-3 w-3 -translate-y-1/2 translate-x-1/2 transform rounded-full opacity-0 shadow-[var(--vora-shadow-sm)] group-hover:opacity-100" style={{ background: 'var(--vora-accent-500)' }} />
                                </div>
                                <input
                                    {...timeshiftBar.input}
                                    aria-label="Playback position"
                                    className="absolute inset-0 h-full w-full cursor-pointer opacity-0"
                                />
                            </div>
                        )}
                    </div>
                </div>
            )}

            {!isMinimized && !showOverlayGuide && <PlayerKeyIndicator indicator={keyIndicator} />}

            {showInfo && !isMinimized && (
                <LiveTvInfoPanel
                    activeProgram={activeProgram}
                    channel={currentChannel}
                    providerName={currentChannel?.playlistName}
                    pictureSize={pictureSize}
                    formatTime={formatTime}
                />
            )}

            {showOverlayGuide && !isMinimized && (
                <div
                    className="animate-in fade-in absolute inset-0 z-[9002] flex flex-col duration-300"
                >
                    <div className="flex h-[40vh] shrink-0" style={{ borderBottom: '1px solid var(--vora-border-subtle)' }}>
                        <button
                            type="button"
                            onClick={closeOverlayGuide}
                            title="Back to the player"
                            aria-label="Back to the player"
                            className="relative w-1/2 cursor-pointer bg-transparent shadow-[var(--vora-shadow-overlay)] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-[var(--vora-accent-500)] lg:w-[40%]"
                        />
                        {/* Compact under 500px tall (a phone on its side): the full sizes
                            filled the panel's 40% of the height and pushed the
                            description out of sight. */}
                        <div className="relative flex-1 overflow-y-auto p-8 [@media(max-height:500px)]:p-3" style={{ background: 'var(--vora-bg-surface)' }}>
                            <button
                                type="button"
                                onClick={closeOverlayGuide}
                                className="vora-pill vora-focus-fill absolute right-6 top-6 inline-flex cursor-pointer items-center gap-1.5 rounded-full px-3 py-1.5 text-xs font-semibold [@media(max-height:500px)]:right-2 [@media(max-height:500px)]:top-2"
                            >
                                Close
                                <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2"><line x1="18" y1="6" x2="6" y2="18" /><line x1="6" y1="6" x2="18" y2="18" /></svg>
                            </button>
                            <div className="mb-4 flex items-center gap-4 pr-20 [@media(max-height:500px)]:mb-1 [@media(max-height:500px)]:gap-2">
                                <div
                                    className="relative flex h-16 w-16 shrink-0 items-center justify-center overflow-hidden rounded-full [@media(max-height:500px)]:h-8 [@media(max-height:500px)]:w-8"
                                    style={{ background: 'var(--vora-bg-sunken)', border: '1px solid var(--vora-border-subtle)' }}
                                >
                                    {displayChannel?.logoUrl && <img src={secureImageUrl(displayChannel.logoUrl)} alt="" className="max-h-[80%] max-w-[80%] object-contain" />}
                                </div>
                                <div>
                                    <h2 className="m-0 text-2xl font-semibold [@media(max-height:500px)]:text-base" style={{ color: 'var(--vora-text-primary)', letterSpacing: '-0.01em' }}>
                                        {displayChannel?.channelNumber && (
                                            <span className="mr-2 font-medium tabular-nums" style={{ color: 'var(--vora-text-muted)' }}>{displayChannel.channelNumber}</span>
                                        )}
                                        {displayChannel?.name || currentMedia.title}
                                    </h2>
                                    {displayChannel?.groupTitle && (
                                        <span className="text-[10px] font-semibold uppercase tracking-widest [@media(max-height:500px)]:text-[9px]" style={{ color: 'var(--vora-accent-text)' }}>
                                            {displayChannel.groupTitle.replace(/;/g, ' • ')}
                                        </span>
                                    )}
                                </div>
                            </div>
                            <h3 className="m-0 mb-2 text-xl font-semibold [@media(max-height:500px)]:mb-0.5 [@media(max-height:500px)]:text-sm" style={{ color: 'var(--vora-text-secondary)' }}>{displayProgram?.title || 'Live TV'}</h3>
                            <p className="m-0 max-w-3xl text-sm leading-relaxed [@media(max-height:500px)]:text-xs [@media(max-height:500px)]:leading-snug" style={{ color: 'var(--vora-text-muted)' }}>{displayProgram?.description}</p>
                        </div>
                    </div>
                    <div className="h-[60vh] w-full flex-1" style={{ background: 'var(--vora-bg-canvas)' }}>
                        <LiveTvGuide
                            isEmbedded={true}
                            currentPlayingChannelId={currentMedia.id}
                            onHoverProgram={(channel, program) => setHoveredGuideItem({ channel, program })}
                            onPlayChannel={(channel, program) => {
                                setIsVideoLoading(true);
                                playMedia({
                                    id: channel.id, title: channel.name, subtitle: program ? program.title : 'Live TV',
                                    posterUrl: secureImageUrl(channel.logoUrl), streamUrl: channel.streamUrl, serverId: currentMedia.serverId, container: 'hls', playbackContextType: 'LiveTv',
                                });
                                closeOverlayGuide();
                            }}
                        />
                    </div>
                </div>
            )}

            {showRecordModal && currentChannel && activeProgram && (
                <LiveTvRecordModal
                    channel={currentChannel}
                    program={activeProgram}
                    formatTime={formatTime}
                    recordRetention={recordRetention}
                    onChangeRetention={setRecordRetention}
                    onRecordEpisode={async () => {
                        const activeServer = serverVault.getActiveServer();
                        const profileId = profileIdForServer(activeServer?.id);
                        if (!profileId) { await dialog.alert("No active profile. Re-select a profile to schedule recordings."); return; }
                        await dvrService.scheduleRecording(profileId, currentChannel.id, activeProgram.title, activeProgram.id, false, 0, activeServer?.id);
                        const newSessions = await dvrService.getRecordingSessions(profileId, activeServer?.id);
                        setRecordingSessions(newSessions);
                        setShowRecordModal(false);
                        await dialog.alert("Episode scheduled for recording.");
                    }}
                    onRecordSeries={async () => {
                        const activeServer = serverVault.getActiveServer();
                        const profileId = profileIdForServer(activeServer?.id);
                        if (!profileId) { await dialog.alert("No active profile. Re-select a profile to schedule recordings."); return; }
                        await dvrService.scheduleRecording(profileId, currentChannel.id, activeProgram.title, activeProgram.id, true, recordRetention, activeServer?.id);
                        const newSessions = await dvrService.getRecordingSessions(profileId, activeServer?.id);
                        setRecordingSessions(newSessions);
                        setShowRecordModal(false);
                        await dialog.alert("Series scheduled for recording.");
                    }}
                    onCancel={() => setShowRecordModal(false)}
                />
            )}
        </div>
    );
}