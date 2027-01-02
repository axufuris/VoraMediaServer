import { useState, useEffect } from 'react';
import { useNavigate } from 'react-router-dom';
import { isAxiosError } from 'axios';
import { authService } from '../../api/Auth/authService';
import { defaultApiBaseUrl } from '../../utils/apiBase';
import { StorageKeys, SessionKeys } from '../../utils/storageKeys';
import AuthLayout from '../../layouts/AuthLayout';
import Button from '../../components/Client/Primitives/Button';
import { TextField } from '../../components/Client/Primitives/Field';

export default function SetupPage() {
    const navigate = useNavigate();
    const [email, setEmail] = useState('');
    const [password, setPassword] = useState('');
    const [displayName, setDisplayName] = useState('');
    const [serverName, setServerName] = useState('');
    const [error, setError] = useState('');
    const [isSubmitting, setIsSubmitting] = useState(false);

    const getTargetUrl = () => {
        const pending = sessionStorage.getItem(SessionKeys.pendingServerUrl);
        if (pending) return pending;
        const envUrl = defaultApiBaseUrl();
        return envUrl.endsWith('/api') ? envUrl.slice(0, -4) : envUrl;
    };

    useEffect(() => {
        const targetUrl = getTargetUrl();
        authService.probeServer(targetUrl)
            .then(status => {
                if (status.isClaimed) navigate('/login');
            })
            .catch(err => {
                console.error("Failed to connect to backend:", err);
                setError("Cannot connect to the server. Is the backend running?");
            });
    }, [navigate]);

    const handleSubmit = async (e: React.SyntheticEvent) => {
        e.preventDefault();
        if (isSubmitting) return;
        setError('');
        setIsSubmitting(true);
        try {
            const targetUrl = getTargetUrl();
            const auth = await authService.setupServerAt(targetUrl, email, password, displayName, serverName);

            sessionStorage.setItem(SessionKeys.pendingServerUrl, targetUrl);
            sessionStorage.setItem(SessionKeys.pendingUserToken, auth.accessToken);
            sessionStorage.setItem('pending_user_id', auth.userId);
            sessionStorage.setItem('pending_server_name', serverName.trim() || 'Vora Server');
            sessionStorage.setItem(SessionKeys.freshServerSetup, 'true');

            localStorage.setItem(StorageKeys.accountToken, auth.accessToken);
            localStorage.setItem(StorageKeys.userId, auth.userId);

            navigate('/profiles');
        } catch (err) {
            if (isAxiosError(err)) {
                setError(err.response?.data?.message || 'Failed to claim server.');
            } else {
                setError('An unexpected error occurred.');
            }
            setIsSubmitting(false);
        }
    };

    return (
        <AuthLayout title="Claim Server" subtitle="Create the master admin account for Vora.">
            {error && (
                <div
                    className="p-3 rounded mb-6 text-sm"
                    style={{
                        color: 'var(--vora-danger-text)',
                        background: 'var(--vora-danger-soft)',
                        border: '1px solid var(--vora-danger-500)',
                    }}
                >
                    {error}
                </div>
            )}

            <form onSubmit={handleSubmit} className="space-y-5">
                <div>
                    <label htmlFor="setup-server-name" className="block text-sm font-medium mb-1" style={{ color: 'var(--vora-text-muted)' }}>Server Name</label>
                    <TextField id="setup-server-name" autoFocus type="text" maxLength={100} value={serverName} onChange={e => setServerName(e.target.value)} className="w-full" placeholder="Vora Server" />
                    <p className="mt-1 text-xs" style={{ color: 'var(--vora-text-muted)' }}>What this server is called in apps and emails. You can change it later under Settings.</p>
                </div>
                <div>
                    <label htmlFor="setup-display-name" className="block text-sm font-medium mb-1" style={{ color: 'var(--vora-text-muted)' }}>Your Name</label>
                    <TextField id="setup-display-name" required type="text" value={displayName} onChange={e => setDisplayName(e.target.value)} className="w-full" placeholder="e.g. Andy" />
                </div>
                <div>
                    <label className="block text-sm font-medium mb-1" style={{ color: 'var(--vora-text-muted)' }}>Email</label>
                    <TextField required type="email" value={email} onChange={e => setEmail(e.target.value)} className="w-full" />
                </div>
                <div>
                    <label className="block text-sm font-medium mb-1" style={{ color: 'var(--vora-text-muted)' }}>Password</label>
                    <TextField required type="password" value={password} onChange={e => setPassword(e.target.value)} className="w-full" />
                </div>
                <Button variant="primary" type="submit" disabled={isSubmitting} className="w-full mt-4">
                    {isSubmitting ? 'Claiming server…' : 'Create Admin Account'}
                </Button>
            </form>
        </AuthLayout>
    );
}
