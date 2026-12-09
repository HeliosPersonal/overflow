'use client';

import Link from "next/link";
import {useTagStore} from "@/lib/hooks/useTagStore";
import {useRouter, useSearchParams} from "next/navigation";
import {Key} from "react";
import SearchInput from "@/components/nav/SearchInput";
import {Tabs} from '@heroui/react';
import {Button} from '@/components/ui/Button';

type Props = {
    tag?: string;
    total: number;
}

export default function QuestionsHeader({tag, total}: Props) {
    const router = useRouter();
    const searchParams = useSearchParams();
    const selectedTag = useTagStore(state => state.getTagBySlug(tag ?? ''))
    const tabs = [
        {key: 'newest', label: 'Newest'},
        {key: 'active', label: 'Active'},
        {key: 'unanswered', label: 'Unanswered'},
    ]

    const selected = searchParams.get('sort') ?? 'newest';

    const handleTabChange = (tab: Key) => {
        const params = new URLSearchParams(searchParams);
        params.set('sort', tab.toString());
        router.push(`?${params.toString()}`);
    }

    return (
        <div className='flex flex-col w-full border-b border-content2 gap-3 pb-3 pt-3'>
            <div className='flex flex-col sm:flex-row sm:justify-between gap-3 px-4 sm:px-6'>
                <div className='flex flex-col items-start gap-1'>
                    <h1 className='text-lg sm:text-2xl'>
                        {tag ? `[${tag}]` : 'Newest Questions'}
                    </h1>
                    <p className='font-light text-sm text-foreground-500'>{selectedTag?.description}</p>
                </div>
                <Link href='/questions/ask' className='shrink-0 self-start'>
                    <Button size='sm' className='sm:hidden'>
                        Ask
                    </Button>
                    <Button className='hidden sm:flex'>
                        Ask Question
                    </Button>
                </Link>
            </div>
            <div className='px-4 sm:px-6'>
                <SearchInput />
            </div>
            <div className='flex flex-col sm:flex-row sm:justify-between gap-2 px-4 sm:px-6 items-start sm:items-center'>
                <div className='text-sm sm:text-base'>{total} {total === 1 ? 'Question' : 'Questions'}</div>
                <div className='flex items-center gap-4'>
                    <Tabs selectedKey={selected} onSelectionChange={handleTabChange}>
                        <Tabs.ListContainer>
                            <Tabs.List aria-label='Sort questions'>
                                {tabs.map(item => (
                                    <Tabs.Tab key={item.key} id={item.key}>
                                        {item.label}
                                        <Tabs.Indicator/>
                                    </Tabs.Tab>
                                ))}
                            </Tabs.List>
                        </Tabs.ListContainer>
                    </Tabs>
                </div>
            </div>
        </div>
    );
}