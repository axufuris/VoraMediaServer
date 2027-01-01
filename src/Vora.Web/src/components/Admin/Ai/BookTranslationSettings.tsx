import BookAiSwitch from './BookAiSwitch';

export default function BookTranslationSettings({ serverId, sentTo }: { serverId?: string; sentTo?: string }) {
    return (
        <BookAiSwitch setting="enableBookTranslation" title="Translate in books" serverId={serverId}>
            <p>Adds Translate to the words a reader selects in an e-book, for every profile on this server.</p>
            <p>
                What leaves this server: the selected words, up to 1,500 characters at a time, sent to {sentTo ?? 'the AI connection above'} when a reader presses Translate. It is off until you turn it on. The book&apos;s title, names, notes and the rest of the page are not sent.
            </p>
        </BookAiSwitch>
    );
}
