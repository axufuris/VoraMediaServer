import { createContext, useContext } from 'react';
import type { TemplateStyle } from './types';
import { ClientTemplateContext } from './useClientTemplate';

/** The style of a template that is being previewed, in place of the one in use. */
export const TemplateStyleContext = createContext<TemplateStyle | null>(null);

export function useTemplateStyle(): TemplateStyle | undefined {
    const previewed = useContext(TemplateStyleContext);
    const inUse = useContext(ClientTemplateContext);
    return previewed ?? inUse?.active.style;
}
