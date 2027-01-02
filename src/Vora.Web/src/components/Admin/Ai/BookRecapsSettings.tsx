import BookAiSwitch from './BookAiSwitch';

export default function BookRecapsSettings({ serverId, sentTo }: { serverId?: string; sentTo?: string }) {
    return (
        <BookAiSwitch setting="enableBookRecaps" title="Book recaps" serverId={serverId}>
            <p>Lets readers ask for a recap of an e-book and a list of its characters, up to the page they are on. Each profile has to turn recaps on for itself first.</p>
            <p>
                What leaves this server: the text of the book up to that page, sent to {sentTo ?? 'the AI connection above'} when a reader asks. It is off until you turn it on. Titles, names, notes and highlights are not sent. A long book is sent once in parts of about 6,000 tokens, and only the new pages after that. A model you run yourself needs room for about 8,000 tokens.
            </p>
        </BookAiSwitch>
    );
}
