import { createContext, useContext } from 'react';

export const PlayerCoversPageContext = createContext(false);

export const usePlayerCoversPage = (): boolean => useContext(PlayerCoversPageContext);
