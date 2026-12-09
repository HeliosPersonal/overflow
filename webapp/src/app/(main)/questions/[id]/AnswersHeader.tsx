'use client';

import {usePathname, useRouter, useSearchParams} from "next/navigation";
import {SelectField} from '@/components/ui/SelectField';

type Props = {
    answerCount: number;
}

export default function AnswersHeader({answerCount}: Props) {
    const router = useRouter();
    const pathname = usePathname();
    const searchParams = useSearchParams();
    
    const current = searchParams.get('sort') === 'created' ? 'created' : 'highScore';
    
    const handleSort = (key: string) => {
        const params = new URLSearchParams(searchParams);
        if (key === 'highScore') {
            params.delete('sort');
        } else {
            params.set('sort', key);
        }
        router.replace(`${pathname}?${params}`, {scroll: false});
    }
    
    return (
        <div className='flex items-center justify-between pt-3 w-full px-3 sm:px-6'>
            <h2 className='text-base sm:text-xl'>{answerCount} {answerCount === 1 ? 'Answer' : 'Answers'}</h2>
            <div className='flex items-center gap-3 justify-end w-auto max-w-[200px] sm:max-w-[240px] ml-auto'>
                <SelectField
                    aria-label='Select sorting'
                    value={current}
                    onChange={handleSort}
                    options={[
                        {id: 'highScore', label: 'Highest score (default)'},
                        {id: 'created', label: 'Date created'},
                    ]}
                />
            </div>
        </div>
    );
}