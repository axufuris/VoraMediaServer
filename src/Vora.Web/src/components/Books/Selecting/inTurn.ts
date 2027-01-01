export interface Failed<T> {
    item: T;
    error: Error;
}

export async function inTurn<T>(items: readonly T[], work: (item: T, index: number) => Promise<void>, onDone: (done: number) => void): Promise<Failed<T>[]> {
    const failed: Failed<T>[] = [];
    for (const [index, item] of items.entries()) {
        try {
            await work(item, index);
        } catch (error) {
            console.error('Failed to change a title', error);
            failed.push({ item, error: error instanceof Error ? error : new Error(String(error)) });
        }
        onDone(index + 1);
    }
    return failed;
}
