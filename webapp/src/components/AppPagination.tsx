'use client';

import {useRouter, useSearchParams} from "next/navigation";
import {Pagination} from '@heroui/react';
import {Button} from '@/components/ui/Button';

type Props = {
    totalCount: number;
}

const PAGE_SIZES = [5, 10, 20];
const DEFAULT_PAGE_SIZE = 5;

/** Page numbers to render: always first/last, a window around the current page, ellipses elsewhere. */
function getPageItems(current: number, total: number): (number | 'ellipsis-start' | 'ellipsis-end')[] {
    if (total <= 7) return Array.from({length: total}, (_, i) => i + 1);
    const pages = new Set([1, total, current - 1, current, current + 1]);
    const sorted = [...pages].filter(p => p >= 1 && p <= total).sort((a, b) => a - b);
    const items: (number | 'ellipsis-start' | 'ellipsis-end')[] = [];
    sorted.forEach((p, i) => {
        const prev = sorted[i - 1];
        if (prev !== undefined && p - prev > 1) items.push(i === 1 ? 'ellipsis-start' : 'ellipsis-end');
        items.push(p);
    });
    return items;
}

export default function AppPagination({totalCount}: Props) {
    const router = useRouter();
    const searchParams = useSearchParams();

    const currentPage = Number(searchParams.get('page')) || 1;
    const pageSize = Number(searchParams.get('pageSize')) || DEFAULT_PAGE_SIZE;
    const totalPages = Math.max(1, Math.ceil(totalCount / pageSize));

    const updateURL = (page: number, size: number) => {
        const params = new URLSearchParams(searchParams);
        params.set('page', page.toString());
        params.set('pageSize', size.toString());
        router.push(`?${params.toString()}`, {scroll: false});
    };

    return (
        <div className='bg-content1 border-t border-content3 flex flex-col sm:flex-row sm:justify-between items-center gap-3 pt-3 pb-4 px-4 sm:px-6'>
            <div className='flex items-center gap-2'>
                <span className='text-xs sm:text-sm text-foreground-500'>Page size: </span>
                <div className='flex items-center gap-1'>
                    {PAGE_SIZES.map(size => (
                        <Button
                            key={size}
                            type='button'
                            variant={size === pageSize ? 'secondary' : 'ghost'}
                            className={size === pageSize ? 'bg-content3 text-foreground-800' : 'text-foreground-500'}
                            isIconOnly
                            size='sm'
                            onPress={() => updateURL(1, size)}
                        >
                            {size}
                        </Button>
                    ))}
                </div>
            </div>
            <div className='flex items-center gap-2 sm:gap-3'>
                <span className='text-xs sm:text-sm text-default-500'>
                    Page {currentPage} of {totalPages}
                </span>
                <Pagination size='sm'>
                    <Pagination.Content>
                        <Pagination.Item>
                            <Pagination.Previous isDisabled={currentPage === 1} onPress={() => updateURL(currentPage - 1, pageSize)}>
                                <Pagination.PreviousIcon />
                            </Pagination.Previous>
                        </Pagination.Item>
                        {getPageItems(currentPage, totalPages).map(item => (
                            <Pagination.Item key={item}>
                                {typeof item === 'number' ? (
                                    <Pagination.Link
                                        isActive={item === currentPage}
                                        onPress={() => updateURL(item, pageSize)}
                                    >
                                        {item}
                                    </Pagination.Link>
                                ) : <Pagination.Ellipsis />}
                            </Pagination.Item>
                        ))}
                        <Pagination.Item>
                            <Pagination.Next isDisabled={currentPage === totalPages} onPress={() => updateURL(currentPage + 1, pageSize)}>
                                <Pagination.NextIcon />
                            </Pagination.Next>
                        </Pagination.Item>
                    </Pagination.Content>
                </Pagination>
            </div>
        </div>
    );
}