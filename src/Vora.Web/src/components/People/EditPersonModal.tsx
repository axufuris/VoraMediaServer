import { useEffect, useRef, useState } from 'react';
import { videoPeopleService, type PictureCrop, type TaggedPerson, type VideoPersonDetails } from '../../api/Media/videoPeopleService';
import { errorDetail } from '../../utils/apiError';
import Button from '../Client/Primitives/Button';
import { SelectField, TextArea, TextField } from '../Client/Primitives/Field';
import MediaPlaceholder from '../Client/Primitives/MediaPlaceholder';
import { Modal, ModalHeader } from '../Common/Modal';
import SquareCropper from './SquareCropper';
import { useVideoFrame } from './useVideoFrame';

interface EditPersonModalProps {
    person: TaggedPerson;
    videoId?: string;
    serverId?: string;
    onClose: () => void;
    onSaved: () => void;
}

type PhotoChange = { kind: 'file'; file: File; url: string } | { kind: 'frame' } | { kind: 'remove' };

const MAX_NOTE = 2000;
const PICTURE_TYPES = ['image/jpeg', 'image/png', 'image/webp'];
const UNREADABLE_PICTURE = "This picture can't be shown. Try a JPEG, PNG or WebP file.";

const previewOf = (file: File, type: string): string => URL.createObjectURL(new Blob([file], { type }));

const clock = (seconds: number): string => {
    const [hours, minutes, rest] = [Math.floor(seconds / 3600), Math.floor(seconds / 60) % 60, Math.floor(seconds) % 60];
    const end = `${String(minutes).padStart(hours ? 2 : 1, '0')}:${String(rest).padStart(2, '0')}`;
    return hours ? `${hours}:${end}` : end;
};

export default function EditPersonModal({ person, videoId, serverId, onClose, onSaved }: EditPersonModalProps) {
    const [details, setDetails] = useState<VideoPersonDetails | null>(null);
    const [name, setName] = useState(person.name);
    const [birthday, setBirthday] = useState('');
    const [note, setNote] = useState('');
    const [photo, setPhoto] = useState<PhotoChange | null>(null);
    const [crop, setCrop] = useState<PictureCrop | null>(null);
    const [frameVideoId, setFrameVideoId] = useState('');
    const [seconds, setSeconds] = useState(0);
    const [saving, setSaving] = useState(false);
    const [failure, setFailure] = useState<string | null>(null);
    const fileRef = useRef<HTMLInputElement>(null);

    useEffect(() => {
        let current = true;
        videoPeopleService.getPerson(person.id, serverId)
            .then(found => {
                if (!current) return;
                setDetails(found);
                setBirthday(found.birthday ?? '');
                setNote(found.note ?? '');
            })
            .catch(error => { if (current) setFailure(errorDetail(error, "Couldn't load this person")); });
        return () => { current = false; };
    }, [person.id, serverId]);

    const fileUrl = photo?.kind === 'file' ? photo.url : undefined;
    useEffect(() => () => { if (fileUrl) URL.revokeObjectURL(fileUrl); }, [fileUrl]);

    const videos = details?.videos ?? [];
    const frameVideo = videos.find(video => video.id === frameVideoId);
    const length = Math.max(Math.floor(frameVideo?.durationSeconds ?? 0) - 1, 0);
    const frame = useVideoFrame(photo?.kind === 'frame' ? frameVideoId : undefined, seconds, serverId);
    const pickedUrl = photo?.kind === 'file' ? photo.url : photo?.kind === 'frame' ? frame.url : undefined;
    const currentUrl = photo?.kind === 'remove' ? null : details?.photoUrl ?? person.photoUrl;

    const pickPhoto = (next: PhotoChange | null) => {
        setFailure(null);
        setCrop(null);
        setPhoto(next);
    };

    const pickVideo = (id: string) => {
        setFrameVideoId(id);
        setCrop(null);
        setSeconds(Math.floor((videos.find(video => video.id === id)?.durationSeconds ?? 0) / 3));
    };

    const save = async () => {
        setSaving(true);
        setFailure(null);
        try {
            await videoPeopleService.updatePerson(person.id, { name: name.trim(), birthday: birthday || null, note: note.trim() || null }, serverId);
            if (photo?.kind === 'file' && crop) await videoPeopleService.uploadPhoto(person.id, photo.file, crop, serverId);
            else if (photo?.kind === 'frame' && crop) await videoPeopleService.useVideoFrame(person.id, frameVideoId, seconds, crop, serverId);
            else if (photo?.kind === 'remove') await videoPeopleService.removePhoto(person.id, serverId);
            onSaved();
            onClose();
        } catch (error) {
            setFailure(errorDetail(error, "Couldn't save"));
            setSaving(false);
        }
    };

    const waitsForPicture = (photo?.kind === 'file' || photo?.kind === 'frame') && (!crop || (photo.kind === 'frame' && (frame.isLoading || !!frame.failure)));
    const shownFailure = failure ?? frame.failure;

    return (
        <Modal isOpen onClose={saving ? () => undefined : onClose} size="2xl" surface="gray-900" label={`Edit ${person.name}`} cardClassName="flex max-h-[90vh] flex-col overflow-hidden">
            <ModalHeader title="Edit person" subtitle="Names, photos and notes stay on this server. Nobody is looked up online." onClose={onClose} closeDisabled={saving} />
            <div className="min-h-0 flex-1 overflow-y-auto p-6 max-md:p-4">
                <div className="grid gap-6 md:grid-cols-[15rem_1fr]">
                    <div className="flex flex-col items-center gap-3">
                        {pickedUrl ? (
                            <SquareCropper
                                key={photo?.kind === 'frame' ? frameVideoId : pickedUrl}
                                src={pickedUrl}
                                crop={crop}
                                onChange={setCrop}
                                onFailed={() => {
                                    pickPhoto(null);
                                    setFailure(UNREADABLE_PICTURE);
                                }}
                            />
                        ) : (
                            <div className="aspect-square w-60 overflow-hidden rounded-[var(--vora-shape-card)] border border-[var(--vora-border-subtle)]" aria-busy={photo?.kind === 'frame'}>
                                {currentUrl ? <img src={currentUrl} alt={person.name} className="h-full w-full object-cover" /> : <MediaPlaceholder title={person.name} variant="actor" />}
                            </div>
                        )}
                        {photo?.kind === 'frame' && (
                            <div className="flex w-60 flex-col gap-2">
                                <SelectField aria-label="Video to take the photo from" value={frameVideoId} onChange={event => pickVideo(event.target.value)}>
                                    {videos.map(video => <option key={video.id} value={video.id}>{video.title}</option>)}
                                </SelectField>
                                <label className="flex items-center gap-3 text-xs tabular-nums" style={{ color: 'var(--vora-text-muted)' }}>
                                    {clock(seconds)}
                                    <input
                                        type="range"
                                        aria-label="Moment in the video"
                                        aria-valuetext={clock(seconds)}
                                        min={0}
                                        max={length}
                                        step={1}
                                        value={seconds}
                                        onChange={event => setSeconds(Number(event.target.value))}
                                        className="h-1.5 w-full cursor-pointer accent-[var(--vora-accent-500)]"
                                    />
                                </label>
                            </div>
                        )}
                        <div className="flex w-60 flex-wrap justify-center gap-2">
                            <Button type="button" size="xs" onClick={() => fileRef.current?.click()}>Upload photo…</Button>
                            {videos.length > 0 && photo?.kind !== 'frame' && (
                                <Button
                                    type="button"
                                    size="xs"
                                    onClick={() => {
                                        pickPhoto({ kind: 'frame' });
                                        pickVideo(videos.find(video => video.id === videoId)?.id ?? videos[0].id);
                                    }}
                                >
                                    Use a video frame…
                                </Button>
                            )}
                            {photo && <Button type="button" size="xs" onClick={() => pickPhoto(null)}>Keep the old photo</Button>}
                            {!photo && currentUrl && <Button type="button" size="xs" onClick={() => pickPhoto({ kind: 'remove' })}>Remove photo</Button>}
                        </div>
                        <input
                            ref={fileRef}
                            type="file"
                            accept={PICTURE_TYPES.join(',')}
                            aria-label="Photo file"
                            className="hidden"
                            onChange={event => {
                                const file = event.target.files?.[0];
                                event.target.value = '';
                                if (!file) return;
                                const type = PICTURE_TYPES.find(known => known === file.type);
                                if (type) pickPhoto({ kind: 'file', file, url: previewOf(file, type) });
                                else setFailure(UNREADABLE_PICTURE);
                            }}
                        />
                    </div>
                    <div className="flex min-w-0 flex-col gap-4 text-sm" style={{ color: 'var(--vora-text-secondary)' }}>
                        <label className="flex flex-col gap-1.5">Name<TextField value={name} maxLength={120} onChange={event => setName(event.target.value)} /></label>
                        <label className="flex flex-col gap-1.5">Birthday (optional)<TextField type="date" value={birthday} disabled={!details} onChange={event => setBirthday(event.target.value)} /></label>
                        <label className="flex flex-col gap-1.5">Note (optional)<TextArea rows={5} maxLength={MAX_NOTE} value={note} disabled={!details} onChange={event => setNote(event.target.value)} /></label>
                    </div>
                </div>
            </div>
            <div className="flex shrink-0 items-center justify-between gap-3 border-t border-[var(--vora-border-subtle)] p-5 max-md:flex-col max-md:items-stretch">
                <p className="m-0 min-w-0 text-sm" role={shownFailure ? 'alert' : undefined} style={{ color: 'var(--vora-danger-text)' }}>{shownFailure}</p>
                <div className="flex shrink-0 justify-end gap-3">
                    <Button type="button" variant="secondary" disabled={saving} onClick={onClose}>Cancel</Button>
                    <Button type="button" variant="primary" disabled={saving || !details || !name.trim() || waitsForPicture} onClick={() => { void save(); }}>{saving ? 'Saving…' : 'Save'}</Button>
                </div>
            </div>
        </Modal>
    );
}
