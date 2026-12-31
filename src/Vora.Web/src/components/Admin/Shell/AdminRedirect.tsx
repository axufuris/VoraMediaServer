import { Navigate, useParams } from 'react-router-dom';
import { resolveAdminPath } from './adminNavData';

/** Sends a page's old address to where it lives now, keeping the server in the address. */
export default function AdminRedirect({ to }: { to: string }) {
    const { serverId } = useParams<{ serverId?: string }>();
    return <Navigate to={resolveAdminPath(to, serverId)} replace />;
}
