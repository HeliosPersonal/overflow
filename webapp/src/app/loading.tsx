import LoadingSpinner from '@/components/ui/LoadingSpinner';

export default function Loading() {
    return (
        <div className='h-full flex items-center justify-center'>
            <LoadingSpinner label='Loading...' />
        </div>
    );
}
