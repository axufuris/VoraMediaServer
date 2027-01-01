import CheckboxRow from '../Primitives/CheckboxRow';
import { LIBRARY_INFO } from './libraryFieldInfo';

interface ReadAlongFieldsProps {
    isEbookLibrary: boolean;
    isOn: boolean;
    savesBesideBooks: boolean;
    onToggle: (isOn: boolean) => void;
    onToggleBesideBooks: (saves: boolean) => void;
}

export default function ReadAlongFields({ isEbookLibrary, isOn, savesBesideBooks, onToggle, onToggleBesideBooks }: ReadAlongFieldsProps) {
    return (
        <div className="space-y-4">
            <CheckboxRow checked={isOn} onChange={onToggle} label="Analyze for read-along" info={LIBRARY_INFO.readAlong} />
            {isEbookLibrary && (
                <CheckboxRow
                    checked={savesBesideBooks}
                    disabled={!isOn}
                    onChange={onToggleBesideBooks}
                    label="Save read-along files beside the books"
                    info={LIBRARY_INFO.readAlongBesideBooks}
                />
            )}
        </div>
    );
}
