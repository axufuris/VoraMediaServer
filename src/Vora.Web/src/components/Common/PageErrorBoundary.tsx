import { Component, type ErrorInfo, type ReactNode } from 'react';
import EmptyState from '../Client/Primitives/EmptyState';
import Button from '../Client/Primitives/Button';
import { PageFileError } from '../../utils/newBuild';

interface PageErrorBoundaryProps {
    resetKey: string;
    children: ReactNode;
}

interface PageErrorBoundaryState {
    failure: 'file' | 'crash' | null;
}

const DESCRIPTIONS = {
    file: "One of this page's files didn't arrive. The server may be restarting, or a proxy in front of it may be holding on to an old error. Wait a minute, then reload.",
    crash: "Something on this page went wrong. Reloading may help. If it keeps happening, the details are in the browser's console.",
};

export default class PageErrorBoundary extends Component<PageErrorBoundaryProps, PageErrorBoundaryState> {
    state: PageErrorBoundaryState = { failure: null };

    static getDerivedStateFromError(error: unknown): PageErrorBoundaryState {
        return { failure: error instanceof PageFileError ? 'file' : 'crash' };
    }

    componentDidCatch(error: Error, info: ErrorInfo) {
        console.error('A page failed to show', error, info.componentStack);
    }

    componentDidUpdate(previous: PageErrorBoundaryProps) {
        if (this.state.failure && previous.resetKey !== this.props.resetKey) {
            this.setState({ failure: null });
        }
    }

    render() {
        if (!this.state.failure) return this.props.children;
        return (
            <div data-vora-client="" className="fixed inset-0 z-[200] flex items-center justify-center">
                <EmptyState
                    title="This page couldn't be shown"
                    description={DESCRIPTIONS[this.state.failure]}
                    action={(
                        <div className="flex gap-3">
                            <Button variant="primary" type="button" onClick={() => window.location.reload()}>Reload</Button>
                            <Button variant="secondary" type="button" onClick={() => window.location.assign('/')}>Go to Home</Button>
                        </div>
                    )}
                />
            </div>
        );
    }
}
