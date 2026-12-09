import type { ImgHTMLAttributes } from 'react';

/**
 * Plain <img> for avatars. Avatars are generated (DiceBear data URIs / SVG), so the
 * next/image optimizer adds nothing; keeping the lint exception in one place.
 */
export default function AvatarImage({ alt, ...props }: ImgHTMLAttributes<HTMLImageElement> & { alt: string }) {
    // eslint-disable-next-line @next/next/no-img-element
    return <img alt={alt} {...props} />;
}
