'use client';

import {useState} from "react";
import {useRouter, useSearchParams} from "next/navigation";
import {Search} from "lucide-react";
import {Button} from '@/components/ui/Button';
import {TextInput} from '@/components/ui/Field';

/** URL-driven (`?search=`) search box shared by the admin tables; resets to page 1 on change. */
export default function AdminSearchForm({placeholder, className = ''}: {placeholder: string; className?: string}) {
    const router = useRouter();
    const searchParams = useSearchParams();
    const [text, setText] = useState(searchParams.get('search') ?? '');

    const applySearch = (search: string) => {
        const params = new URLSearchParams(searchParams.toString());
        if (search) {
            params.set('search', search);
        } else {
            params.delete('search');
        }
        params.set('page', '1');
        router.push(`?${params.toString()}`, {scroll: false});
    };

    return (
        <form
            onSubmit={e => { e.preventDefault(); applySearch(text.trim()); }}
            className={`flex items-center gap-2 ${className}`}
        >
            <TextInput
                onCanvas
                name="search"
                placeholder={placeholder}
                value={text}
                onValueChange={setText}
                startContent={<Search className="h-4 w-4 text-default-400"/>}
                isClearable
                onClear={() => { setText(''); applySearch(''); }}
            />
            <Button type="submit" size="sm">
                Search
            </Button>
        </form>
    );
}
