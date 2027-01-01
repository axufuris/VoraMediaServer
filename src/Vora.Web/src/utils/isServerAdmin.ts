import { StorageKeys } from './storageKeys';

export const isServerAdmin = (): boolean => localStorage.getItem(StorageKeys.isServerAdmin) === 'true';
