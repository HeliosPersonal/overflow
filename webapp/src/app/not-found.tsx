import Link from "next/link";
import {Button} from '@/components/ui/Button';

export default function NotFound() {
    return (
        <div className='h-full flex items-center justify-center'>
            <div className='text-center space-y-6'>
                <h1 className='text-5xl font-bold'>404 - Page Not Found</h1>
                <p className='text-lg text-foreground-500'>
                    Sorry, the page you are looking for doesn&#39;t exist
                </p>
                <Link href='/'>
                    <Button>Go Home</Button>
                </Link>
            </div>
        </div>
    );
}