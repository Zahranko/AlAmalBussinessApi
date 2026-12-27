namespace AlAmalBusiness.Application.Services.Imp.AiTeam
{
    // The hospital's house look (added 2026-12-27), from its own past posts
    // (embedded as AiTeam.house.*.jpg, IAiImageClient.HouseExamples) and its
    // logo file. The owner: Joud's templates came out in default colours and
    // didn't look like ours. Colours measured from the posts and the logo.
    public partial class AiTeamService
    {
        private const string HouseColours =
            "The hospital's exact colours (measured from its logo and its posts): deep navy #004A87, royal blue #0868AE, " +
            "cyan #13A6D3 and sky blue #00A1E1, light sky #B3DFFA, ice white #F7FAFD, soft lilac #DDCDFC as the one accent " +
            "(label pills), and grey #878787 for small lettering. Use these, not generic or default blues.";

        // For the picture model: the look of the hospital's posts.
        private const string HouseStyleEn =
            "The hospital's house look (from its own posts): either a glowing deep-navy-to-cyan background with soft light, " +
            "bokeh and gentle highlights, or a clean ice-white background with flowing blue waves; one clear, polished hero subject " +
            "lit cleanly in cool blue light, with a lilac or soft pink touch for warmth; premium, crisp and calm, never dull or grey. " +
            HouseColours;

        // For Joud's design brief: what our posts look like and do.
        private const string HouseStyleAr =
            "هوية منشوراتنا كما في منشوراتنا السابقة (الصور المرفقة): خلفية زرقاء متوهجة من الكحلي إلى السماوي مع ضوء ناعم ولمعان، " +
            "أو خلفية بيضاء ناصعة مع أمواج زرقاء؛ عنصر بطل واحد واضح ولامع في الوسط (مكعب ثلج فيه بويضة، قدما طفل خلف زجاج الحاضنة، طبيبة أمام شاشة الأشعة)؛ " +
            "عنوان عربي كبير عريض بالأبيض أو الكحلي؛ سطر فرعي داخل كبسولة مستديرة (سماوية بنص أبيض أو ليلكية بنص كحلي)؛ " +
            "الشعار أعلى اليسار، شارة «44 عاماً من الخبرة والتميز» أعلى اليمين، وشريط التواصل (الموقع، العنوان، الهاتف) أسفل المنشور مع عبارة «من الأمل.. تبدأ الحياة». " +
            "الألوان: كحلي #004A87، أزرق #0868AE، سماوي #13A6D3، سماوي فاتح #B3DFFA، أبيض ثلجي #F7FAFD، ولمسة ليلكي #DDCDFC.";
    }
}
