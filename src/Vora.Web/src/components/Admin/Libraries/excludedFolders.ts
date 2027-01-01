export const isFolderFilter = (filter: string): boolean => /[\\/]/.test(filter);

export const splitFilters = (filters: readonly string[] | undefined): { words: string[]; folders: string[] } => ({
    words: (filters ?? []).filter(filter => !isFolderFilter(filter)),
    folders: (filters ?? []).filter(isFolderFilter),
});
