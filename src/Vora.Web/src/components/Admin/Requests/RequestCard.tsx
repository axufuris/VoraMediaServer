import type { MediaRequestVM, ProviderOptionDto } from '../../../api/Discovery/requestAdminService';
import Button from '../../Client/Primitives/Button';
import { SelectField } from '../../Client/Primitives/Field';
import IconButton from '../../Client/Primitives/IconButton';
import HealthBadge from '../Primitives/HealthBadge';
import InfoTip from '../Primitives/InfoTip';
import RequestProgress from './RequestProgress';
import { isReadingType } from './requestTypes';
import { secureImageUrl } from '../../../utils/secureImageUrl';
import { reasonLabel, sizeSummary } from './approvalText';

interface RequestCardProps {
    request: MediaRequestVM;
    serverId?: string;
    profiles: ProviderOptionDto[];
    selectedProfile?: number;
    onSelectProfile: (profileId: number) => void;
    onOpen?: () => void;
    onApprove: () => void;
    onDelete: () => void;
}

export default function RequestCard({ request, serverId, profiles, selectedProfile, onSelectProfile, onOpen, onApprove, onDelete }: RequestCardProps) {
    return (
        <div className="vora-card overflow-hidden flex">
            <div
                className={`w-28 bg-[var(--vora-bg-sunken)] shrink-0 ${onOpen ? 'cursor-pointer' : ''}`}
                onClick={onOpen}
            >
                {request.posterUrl
                    ? <img src={secureImageUrl(request.posterUrl, 'poster')} alt={request.title} className={`w-full h-full object-cover ${onOpen ? 'hover:opacity-80 transition-opacity' : ''}`} />
                    : <div className="w-full h-full flex items-center justify-center text-[var(--vora-text-disabled)] text-xs">No art</div>}
            </div>
            <div className="p-4 flex-1 flex flex-col min-w-0">
                <div className="flex justify-between items-start mb-1 gap-2">
                    <h3
                        className={`text-sm font-semibold text-[var(--vora-text-primary)] leading-tight line-clamp-2 ${onOpen ? 'cursor-pointer hover:text-[var(--vora-accent-text)] transition-colors' : ''}`}
                        onClick={onOpen}
                    >
                        {request.title}
                    </h3>
                    <IconButton
                        type="button"
                        onClick={onDelete}
                        shape="square" data-tone="danger" className="h-6 w-6 shrink-0"
                        title="Delete request"
                    >
                        <svg className="w-3.5 h-3.5" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M19 7l-.867 12.142A2 2 0 0116.138 21H7.862a2 2 0 01-1.995-1.858L5 7m5 4v6m4-6v6m1-10V4a1 1 0 00-1-1h-4a1 1 0 00-1 1v3M4 7h16" /></svg>
                    </IconButton>
                </div>

                {(request.author || request.bothFormats) && (
                    <p className="mb-1 text-xs text-[var(--vora-text-secondary)]">
                        {[request.author, request.bothFormats ? 'E-book and audiobook' : null].filter(Boolean).join(' · ')}
                    </p>
                )}
                <p className="text-[10px] text-[var(--vora-text-muted)] mb-2">
                    {new Date(request.createdAt).toLocaleDateString()} · {new Date(request.createdAt).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })}
                    {sizeSummary(request.missingEpisodes, request.missingSeasons) && <> · {sizeSummary(request.missingEpisodes, request.missingSeasons)} missing</>}
                </p>

                {request.status === 0 && request.approvalMessages.length > 0 && (
                    <div className="mb-3 rounded-md bg-[var(--vora-bg-sunken)] px-2.5 py-2">
                        <p className="text-[10px] font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-1.5">Why it's waiting</p>
                        <ul className="space-y-1">
                            {request.approvalReasons.map((code, i) => (
                                <li key={code} className="text-[11px] leading-snug text-[var(--vora-text-secondary)]" title={code}>
                                    <span className="font-semibold text-[var(--vora-text-primary)]">{reasonLabel(code)}:</span> {request.approvalMessages[i] ?? ''}
                                </li>
                            ))}
                        </ul>
                    </div>
                )}

                <div className="flex flex-wrap gap-1.5 mb-3">
                    {request.requesters.map(ru => (
                        <div key={ru.profileId} className="flex items-center gap-1.5 bg-[var(--vora-bg-sunken)] px-2 py-0.5 rounded-full">
                            <div className="w-4 h-4 rounded-full bg-[var(--vora-accent-500)] flex items-center justify-center text-[9px] font-bold text-[var(--vora-accent-contrast)] uppercase">{ru.profile.name.charAt(0)}</div>
                            <span className="text-[11px] text-[var(--vora-text-secondary)] pr-1">{ru.profile.name}</span>
                        </div>
                    ))}
                </div>

                <div className="mt-auto">
                    {request.status === 0 && (
                        <>
                            {profiles.length > 0 && (
                                <div className="mb-3">
                                    <div className="mb-1 flex items-center gap-1.5">
                                        <label className="block text-[10px] font-bold text-[var(--vora-text-muted)] uppercase tracking-widest">Quality</label>
                                        <InfoTip label="Quality">The quality to ask the request server for, for this request only. It starts on the request server's own profile.</InfoTip>
                                    </div>
                                    <SelectField
                                        value={selectedProfile ?? ''}
                                        onChange={e => onSelectProfile(parseInt(e.target.value))}
                                        fieldSize="sm"
                                    >
                                        {selectedProfile === undefined && <option value="">The server’s own choice</option>}
                                        {profiles.map(p => <option key={p.id} value={p.id}>{p.name}</option>)}
                                    </SelectField>
                                </div>
                            )}
                            <Button
                                type="button"
                                onClick={onApprove}
                                variant="primary" size="sm" className="w-full"
                            >
                                {request.approvalReasons.includes('COULD_NOT_SEND') ? 'Try again' : 'Approve'}
                            </Button>
                        </>
                    )}
                    {request.status === 3 && isReadingType(request.type) && <RequestProgress requestId={request.id} serverId={serverId} />}
                    {request.status === 3 && (
                        <div className="w-full flex flex-wrap justify-center gap-1.5">
                            <HealthBadge tone="info">{request.assignedServerName ? `Sent to ${request.assignedServerName}` : 'Sent to a request server'}</HealthBadge>
                            {request.autoApproved && <HealthBadge tone="ok" showDot={false}>Approved automatically</HealthBadge>}
                        </div>
                    )}
                    {request.status === 4 && (
                        <div className="w-full flex justify-center"><HealthBadge tone="ok">In library</HealthBadge></div>
                    )}
                </div>
            </div>
        </div>
    );
}
