using Hrms.Platform;

namespace Hrms.Compliance;

/// <param name="Month">With Day, the first day on which it is due in a year. The next one from today on is offered.</param>
public sealed record ReadyDuty(string Key, Area Area, Frequency Frequency, int Month, int Day, int WarnDays, bool NeedsProof, string Source, string Title, string TitleBn, string About, string AboutBn)
{
    public DateOnly Next(DateOnly today)
    {
        var duty = new DutyData(Title, null, null, Area, null, Frequency, new(today.Year - 1, Month, Day), default, WarnDays, NeedsProof);
        return duty.Days(today, today.AddYears(1)).First();
    }
}

/// <summary>
/// What most companies in Bangladesh have to do, as a start. Each customer takes what fits and checks the days: laws change,
/// licences have their own dates, and a lawyer or accountant has to confirm the list.
/// </summary>
public static class ReadyDuties
{
    public static readonly IReadOnlyList<ReadyDuty> All =
    [
        new("tds", Area.Tax, Frequency.Monthly, 1, 14, 5, true, "Income Tax Act 2023; Tax Deducted at Source Rules", "Pay in the tax taken from salaries", "বেতন থেকে কাটা কর জমা",
            "Within 14 days after the end of the month. In June the days are shorter: check them with your accountant.", "মাস শেষ হওয়ার ১৪ দিনের মধ্যে। জুন মাসে সময় কম: হিসাবরক্ষকের সাথে মিলিয়ে নিন।"),
        new("tds-return", Area.Tax, Frequency.Monthly, 1, 15, 5, true, "Income Tax Act 2023, section 177", "Withholding tax return", "উৎসে কর কর্তনের রিটার্ন",
            "The day and how often it is due were changed more than once. The earliest day is entered here: check the present rule with your accountant.", "এই রিটার্নের দিন ও সংখ্যা একাধিকবার বদলেছে। এখানে সবচেয়ে আগের দিনটি দেওয়া আছে: বর্তমান নিয়ম হিসাবরক্ষকের কাছে জেনে নিন।"),
        new("half-year", Area.Labour, Frequency.HalfYearly, 1, 15, 21, true, "Labour Act 2006, section 333; Labour Rules 2015, rule 362, form 80", "Half-yearly statement to the labour inspector", "শ্রম পরিদর্শকের কাছে অর্ধবার্ষিক বিবরণী",
            "Known for 15 July. Check whether the second half of the year is asked for in January or with the yearly statement.", "১৫ জুলাইয়ের মধ্যে দিতে হয় বলে জানা যায়। বছরের দ্বিতীয় অংশ জানুয়ারিতে, না বার্ষিক বিবরণীর সাথে, তা মিলিয়ে নিন।"),
        new("year", Area.Labour, Frequency.Yearly, 2, 15, 30, true, "Labour Act 2006, section 333; Labour Rules 2015, rule 362, form 81", "Yearly statement to the labour inspector", "শ্রম পরিদর্শকের কাছে বার্ষিক বিবরণী",
            "About workers, wages, accidents and leave of the year before.", "আগের বছরের শ্রমিক, মজুরি, দুর্ঘটনা ও ছুটির তথ্য।"),
        new("maternity", Area.Labour, Frequency.Yearly, 2, 15, 21, true, "Labour Rules 2015, rule 39(6)", "Yearly statement about maternity benefit", "মাতৃত্বকালীন সুবিধার বার্ষিক বিবরণী",
            "The rule also names a monthly statement by the 10th of the next month.", "নিয়মে পরের মাসের ১০ তারিখের মধ্যে মাসিক বিবরণীর কথাও আছে।"),
        new("accidents", Area.Safety, Frequency.HalfYearly, 1, 10, 7, true, "Labour Rules 2015, rule 73(2)", "Half-yearly report of accidents", "দুর্ঘটনার অর্ধবার্ষিক প্রতিবেদন",
            "Within 10 working days after each half of the year. The list of incidents here has what is needed.", "প্রতি ছয় মাস শেষে ১০ কর্মদিবসের মধ্যে। দরকারি তথ্য এখানকার ঘটনার তালিকায় আছে।"),
        new("fire-drill", Area.Safety, Frequency.HalfYearly, 3, 1, 21, true, "Labour Rules 2015, rule 55(14), form 22(A)", "Fire drill", "অগ্নিনির্বাপণ মহড়া",
            "At least every six months. Tell the inspector and the nearest fire station 15 days before, and keep the record.", "অন্তত ছয় মাসে একবার। ১৫ দিন আগে পরিদর্শক ও কাছের ফায়ার স্টেশনকে জানান এবং রেকর্ড রাখুন।"),
        new("safety-committee", Area.Safety, Frequency.Quarterly, 3, 1, 14, true, "Labour Act 2006, section 90A; Labour Rules 2015, rules 81 to 85", "Meeting of the safety committee", "সেফটি কমিটির সভা",
            "For places with 50 workers or more. How often it must meet has to be checked.", "৫০ বা তার বেশি শ্রমিকের প্রতিষ্ঠানে। কত দিন পরপর সভা করতে হয় তা মিলিয়ে নিন।"),
        new("participation", Area.Labour, Frequency.EveryTwoMonths, 1, 20, 10, true, "Labour Act 2006, sections 205 to 208", "Meeting of the participation committee", "অংশগ্রহণকারী কমিটির সভা",
            "At least every two months where the committee is required. The minutes go to the authorities.", "যেখানে কমিটি বাধ্যতামূলক সেখানে অন্তত দুই মাসে একবার। কার্যবিবরণী কর্তৃপক্ষকে দিতে হয়।"),
        new("holidays", Area.Labour, Frequency.Yearly, 12, 15, 21, true, "Labour Act 2006, section 118; Labour Rules 2015, rule 110", "Put up the list of festival holidays for the next year", "পরের বছরের উৎসব ছুটির তালিকা টাঙানো",
            "Send a copy to the inspector, and enter the days under Time and leave setup.", "পরিদর্শককে কপি দিন, আর সময় ও ছুটির সেটিংসে দিনগুলো লিখুন।"),
        new("factory-licence", Area.Licence, Frequency.Yearly, 5, 31, 45, true, "Labour Act 2006, section 326; Labour Rules 2015", "Renew the licence of the factory or establishment", "কারখানা বা প্রতিষ্ঠানের লাইসেন্স নবায়ন",
            "Enter the day before your licence ends.", "আপনার লাইসেন্সের মেয়াদ শেষ হওয়ার আগের দিনটি দিন।"),
        new("fire-licence", Area.Licence, Frequency.Yearly, 5, 31, 45, true, "Fire Prevention and Extinction Act 2003", "Renew the fire licence", "ফায়ার লাইসেন্স নবায়ন",
            "Enter the day before your licence ends.", "আপনার লাইসেন্সের মেয়াদ শেষ হওয়ার আগের দিনটি দিন।"),
        new("trade-licence", Area.Licence, Frequency.Yearly, 6, 30, 45, true, "City corporation or municipality", "Renew the trade licence", "ট্রেড লাইসেন্স নবায়ন",
            "Licences usually run until 30 June. Check the day at your city corporation.", "সাধারণত ৩০ জুন পর্যন্ত মেয়াদ থাকে। আপনার সিটি কর্পোরেশনে দিনটি মিলিয়ে নিন।"),
        new("environment", Area.Licence, Frequency.Yearly, 6, 30, 60, true, "Environment Conservation Rules", "Renew the environmental clearance", "পরিবেশগত ছাড়পত্র নবায়ন",
            "Only where the business needs one. How long it runs depends on the class of the business.", "শুধু যে ব্যবসায় এটি লাগে। মেয়াদ ব্যবসার শ্রেণির উপর নির্ভর করে।"),
        new("group-insurance", Area.Labour, Frequency.Yearly, 1, 31, 45, true, "Labour Act 2006, section 99", "Renew the group insurance", "গ্রুপ বীমা নবায়ন",
            "Required from a certain number of permanent workers on. Enter the day on which your policy ends.", "নির্দিষ্ট সংখ্যক স্থায়ী শ্রমিক হলে বাধ্যতামূলক। আপনার পলিসি শেষ হওয়ার দিনটি দিন।"),
        new("profit-share", Area.Labour, Frequency.Yearly, 3, 31, 60, true, "Labour Act 2006, section 234", "Pay the workers' share of the profit into the funds", "শ্রমিকদের মুনাফার অংশ তহবিলে জমা",
            "Within nine months after the end of the business year. The day here is for a year that ends in June.", "হিসাব বছর শেষ হওয়ার নয় মাসের মধ্যে। এখানকার দিনটি জুনে শেষ হওয়া বছরের জন্য।"),
    ];

    public static ReadyDuty Get(string? key) => All.FirstOrDefault(d => d.Key == key) ?? throw new NotFoundException("Duty");
}
