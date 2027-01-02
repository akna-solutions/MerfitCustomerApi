using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MerfitCustomerApi.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Katalog antrenmanlarini hipertrofi ilkelerine gore yeniden duzenler (veri migration'i): kas basina az ama
    /// kaliteli set, 5-12 tekrar araligi, tukenmeye 1-2 tekrar yakin setler, bilesik hareketlerde uzun dinlenme ve
    /// haftada her kasa iki kez ulasilabilen dagilim. HIIT, kardiyo ve mobilite antrenmanlarinin icerigi
    /// degismez. Kapak gorseli olmayan antrenmanlara gercek fotograf eklenir (Unsplash License).
    ///
    /// Satirlar ada gore eslenir. Antrenmani veya hareketlerinden biri bulunmayan veritabaninda (bos/test) o
    /// antrenmana dokunulmaz. Kisisel planlar (WorkoutPlanExercise) ve gecmis kayitlar etkilenmez.
    /// </summary>
    public partial class HypertrophyWorkouts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
            CREATE TEMP TABLE _workout ("Title" text, "DurationMin" integer, "Description" text, "ImageUrl" text) ON COMMIT DROP;
            INSERT INTO _workout VALUES
              ('Beginner Full Body', 35, 'Her büyük kas grubunu az sette, doğru formla çalıştıran başlangıç antrenmanı. Setleri tükenmeye 2-3 tekrar kala bitir; haftada 2-3 gün yapılabilir.', 'https://images.unsplash.com/photo-1518459031867-a89b944bffe4?auto=format&fit=crop&w=1200&q=80'),
              ('Upper Body Strength', 50, 'İtiş ve çekişi dengeleyen üst vücut günü. Az ama kaliteli set: her seti tükenmeye 1-2 tekrar kala bitir, hedef tekrara ulaşınca ağırlığı artır.', 'https://images.unsplash.com/photo-1690731033723-ad718c6e585a?auto=format&fit=crop&w=1200&q=80'),
              ('Lower Body Strength', 45, 'Ön bacak, arka bacak, kalça ve baldırı tek günde çalıştıran alt vücut antrenmanı. Ağır setlerde tam dinlen, tükenmeye 1-2 tekrar pay bırak.', 'https://images.unsplash.com/photo-1675026918756-3413844ea9e5?auto=format&fit=crop&w=1200&q=80'),
              ('Push Day', 45, 'Push/Pull/Legs düzeninin itiş günü: göğüs, omuz ve triceps. Önce ağır basışlar, sonra izolasyon. Setleri tükenmeye 1-2 tekrar kala bitir.', 'https://images.unsplash.com/photo-1692372372344-41aed374b848?auto=format&fit=crop&w=1200&q=80'),
              ('Pull Day', 40, 'Push/Pull/Legs düzeninin çekiş günü: sırt genişliği, sırt kalınlığı ve biceps. Bel erken yorulup seti kısıtlamasın diye ağır deadlift içermez.', 'https://images.unsplash.com/photo-1745329532611-03818982ed31?auto=format&fit=crop&w=1200&q=80'),
              ('Leg Day', 45, 'Push/Pull/Legs düzeninin bacak günü. Squat ile başlar, makinelerle güvenli biçimde tükenmeye yaklaşır. İzolasyon setlerinde 0-1 tekrar pay yeterli.', 'https://images.unsplash.com/photo-1793393443973-1b7861e33490?auto=format&fit=crop&w=1200&q=80'),
              ('Fat Loss HIIT', 30, 'Kısa dinlenme aralıklarıyla kalori yakımını maksimize eden interval antrenmanı.', 'https://images.unsplash.com/photo-1758875570127-b6ff35e42436?auto=format&fit=crop&w=1200&q=80'),
              ('Muscle Building', 50, 'Kas gelişimi odaklı tüm vücut antrenmanı. Kontrollü iniş, tam hareket açıklığı ve tükenmeye 1-2 tekrar yakın setler. Haftada iki kez yapılabilir.', 'https://images.unsplash.com/photo-1690731033723-ad718c6e585a?auto=format&fit=crop&w=1200&q=80'),
              ('Strength Foundations', 50, 'Temel hareketlerde güç kazandıran, kası büyütmeye de yetecek kadar ağır bir antrenman. Uzun dinlen, form bozulmadan seti bitir.', 'https://images.unsplash.com/photo-1653276526709-c424ad920de6?auto=format&fit=crop&w=1200&q=80'),
              ('Home Bodyweight', 35, 'Evde, ekipmansız kas çalıştıran antrenman. Hareketler kolay gelirse inişi 3 saniyeye yavaşlat; setleri tükenmeye 1-2 tekrar kala bitir.', 'https://images.unsplash.com/photo-1674600625236-ad76734fee0d?auto=format&fit=crop&w=1200&q=80'),
              ('Core & Abs', 25, 'Karın ve yan karın için kısa antrenman. Çok tekrar yerine yavaş ve kontrollü tekrar: her tekrarda karnı sık, inişi acele etme.', 'https://images.unsplash.com/photo-1714646442330-9068099f5521?auto=format&fit=crop&w=1200&q=80'),
              ('Cardio Blast', 35, 'Kalp-damar sağlığını geliştiren, orta-yüksek tempolu bir kardiyo antrenmanı.', 'https://images.unsplash.com/photo-1616279967999-726904dc55cd?auto=format&fit=crop&w=1200&q=80'),
              ('Advanced Push', 55, 'Deneyimli sporcular için yüksek hacimli itiş günü. Basışlarda 1-2 tekrar pay bırak, izolasyonların son setini tükenmeye kadar götür.', 'https://images.unsplash.com/photo-1631501700640-cfd8663b9bd7?auto=format&fit=crop&w=1200&q=80'),
              ('Advanced Pull', 45, 'Deneyimli sporcular için yüksek hacimli çekiş günü. Çekişi dirsekle başlat, üstte kısa bekle; son setlerde tükenmeye 1 tekrar yaklaş.', 'https://images.unsplash.com/photo-1598575435247-2572be03bf6d?auto=format&fit=crop&w=1200&q=80'),
              ('Flexibility & Mobility', 25, 'Düşük yoğunluklu hareketlerle esneklik, mobilite ve toparlanmayı destekleyen antrenman.', 'https://images.unsplash.com/photo-1758599879178-e5be0375dee9?auto=format&fit=crop&w=1200&q=80');

            CREATE TEMP TABLE _exercise ("Title" text, "Order" integer, "Name" text, "Sets" integer, "Reps" integer, "RestSeconds" integer, "DurationSeconds" integer) ON COMMIT DROP;
            INSERT INTO _exercise VALUES
              ('Beginner Full Body', 1, 'Leg Press', 2, 10, 120, NULL),
              ('Beginner Full Body', 2, 'Push-Up', 2, 12, 90, NULL),
              ('Beginner Full Body', 3, 'Seated Cable Row', 3, 10, 90, NULL),
              ('Beginner Full Body', 4, 'Leg Curl', 2, 12, 90, NULL),
              ('Beginner Full Body', 5, 'Lateral Raise', 2, 12, 60, NULL),
              ('Beginner Full Body', 6, 'Plank', 2, NULL, 60, 30),
              ('Upper Body Strength', 1, 'Bench Press', 3, 6, 180, NULL),
              ('Upper Body Strength', 2, 'Lat Pulldown', 3, 8, 120, NULL),
              ('Upper Body Strength', 3, 'Shoulder Press', 2, 8, 120, NULL),
              ('Upper Body Strength', 4, 'Seated Cable Row', 2, 10, 120, NULL),
              ('Upper Body Strength', 5, 'Lateral Raise', 2, 12, 90, NULL),
              ('Upper Body Strength', 6, 'Barbell Curl', 2, 10, 90, NULL),
              ('Upper Body Strength', 7, 'Triceps Pushdown', 2, 10, 90, NULL),
              ('Lower Body Strength', 1, 'Back Squat', 3, 6, 180, NULL),
              ('Lower Body Strength', 2, 'Romanian Deadlift', 3, 8, 150, NULL),
              ('Lower Body Strength', 3, 'Leg Press', 2, 10, 120, NULL),
              ('Lower Body Strength', 4, 'Leg Curl', 2, 12, 90, NULL),
              ('Lower Body Strength', 5, 'Calf Raise', 3, 12, 90, NULL),
              ('Push Day', 1, 'Bench Press', 3, 6, 180, NULL),
              ('Push Day', 2, 'Incline Dumbbell Press', 2, 8, 120, NULL),
              ('Push Day', 3, 'Shoulder Press', 2, 8, 120, NULL),
              ('Push Day', 4, 'Cable Crossover', 2, 12, 90, NULL),
              ('Push Day', 5, 'Lateral Raise', 3, 12, 90, NULL),
              ('Push Day', 6, 'Triceps Pushdown', 3, 10, 90, NULL),
              ('Pull Day', 1, 'Lat Pulldown', 3, 8, 120, NULL),
              ('Pull Day', 2, 'Barbell Row', 3, 8, 150, NULL),
              ('Pull Day', 3, 'Seated Cable Row', 2, 10, 120, NULL),
              ('Pull Day', 4, 'Barbell Curl', 3, 8, 90, NULL),
              ('Pull Day', 5, 'Hanging Leg Raise', 2, 10, 90, NULL),
              ('Leg Day', 1, 'Back Squat', 3, 6, 180, NULL),
              ('Leg Day', 2, 'Leg Press', 2, 10, 150, NULL),
              ('Leg Day', 3, 'Leg Curl', 3, 10, 90, NULL),
              ('Leg Day', 4, 'Leg Extension', 3, 12, 90, NULL),
              ('Leg Day', 5, 'Calf Raise', 3, 12, 90, NULL),
              ('Muscle Building', 1, 'Incline Dumbbell Press', 3, 8, 120, NULL),
              ('Muscle Building', 2, 'Lat Pulldown', 3, 8, 120, NULL),
              ('Muscle Building', 3, 'Leg Press', 3, 10, 150, NULL),
              ('Muscle Building', 4, 'Lateral Raise', 3, 12, 90, NULL),
              ('Muscle Building', 5, 'Leg Curl', 2, 10, 90, NULL),
              ('Muscle Building', 6, 'Barbell Curl', 2, 10, 90, NULL),
              ('Muscle Building', 7, 'Overhead Triceps Extension', 2, 10, 90, NULL),
              ('Strength Foundations', 1, 'Back Squat', 3, 5, 180, NULL),
              ('Strength Foundations', 2, 'Bench Press', 3, 5, 180, NULL),
              ('Strength Foundations', 3, 'Barbell Row', 3, 6, 150, NULL),
              ('Strength Foundations', 4, 'Deadlift', 2, 5, 180, NULL),
              ('Strength Foundations', 5, 'Overhead Triceps Extension', 2, 10, 90, NULL),
              ('Home Bodyweight', 1, 'Push-Up', 3, 12, 90, NULL),
              ('Home Bodyweight', 2, 'Bulgarian Split Squat', 3, 12, 90, NULL),
              ('Home Bodyweight', 3, 'Glute Bridge', 3, 15, 60, NULL),
              ('Home Bodyweight', 4, 'Russian Twist', 3, 15, 60, NULL),
              ('Home Bodyweight', 5, 'Plank', 3, NULL, 60, 40),
              ('Core & Abs', 1, 'Crunch', 3, 12, 60, NULL),
              ('Core & Abs', 2, 'Russian Twist', 3, 12, 60, NULL),
              ('Core & Abs', 3, 'Plank', 3, NULL, 60, 40),
              ('Core & Abs', 4, 'Mountain Climber', 2, NULL, 60, 30),
              ('Advanced Push', 1, 'Bench Press', 3, 5, 180, NULL),
              ('Advanced Push', 2, 'Incline Dumbbell Press', 3, 8, 120, NULL),
              ('Advanced Push', 3, 'Arnold Press', 2, 8, 120, NULL),
              ('Advanced Push', 4, 'Cable Crossover', 3, 12, 90, NULL),
              ('Advanced Push', 5, 'Lateral Raise', 4, 12, 90, NULL),
              ('Advanced Push', 6, 'Skull Crusher', 3, 10, 90, NULL),
              ('Advanced Push', 7, 'Overhead Triceps Extension', 2, 12, 90, NULL),
              ('Advanced Pull', 1, 'Pull-Up', 3, 6, 150, NULL),
              ('Advanced Pull', 2, 'Barbell Row', 3, 8, 150, NULL),
              ('Advanced Pull', 3, 'Lat Pulldown', 2, 10, 120, NULL),
              ('Advanced Pull', 4, 'Single-Arm Dumbbell Row', 2, 10, 90, NULL),
              ('Advanced Pull', 5, 'Barbell Curl', 3, 8, 90, NULL),
              ('Advanced Pull', 6, 'Hanging Leg Raise', 2, 10, 90, NULL);

            CREATE TEMP TABLE _equipment ("Title" text, "Name" text) ON COMMIT DROP;
            INSERT INTO _equipment VALUES
              ('Beginner Full Body', 'Antrenman Bankı'),
              ('Beginner Full Body', 'Dambıl (Dumbbell)'),
              ('Beginner Full Body', 'Kablo Makinesi'),
              ('Beginner Full Body', 'Yoga Matı'),
              ('Upper Body Strength', 'Halter (Barbell)'),
              ('Upper Body Strength', 'Dambıl (Dumbbell)'),
              ('Upper Body Strength', 'Antrenman Bankı'),
              ('Upper Body Strength', 'Kablo Makinesi'),
              ('Lower Body Strength', 'Halter (Barbell)'),
              ('Lower Body Strength', 'Dambıl (Dumbbell)'),
              ('Push Day', 'Halter (Barbell)'),
              ('Push Day', 'Dambıl (Dumbbell)'),
              ('Push Day', 'Antrenman Bankı'),
              ('Push Day', 'Kablo Makinesi'),
              ('Pull Day', 'Halter (Barbell)'),
              ('Pull Day', 'Barfiks Barı'),
              ('Pull Day', 'Kablo Makinesi'),
              ('Leg Day', 'Halter (Barbell)'),
              ('Muscle Building', 'Dambıl (Dumbbell)'),
              ('Muscle Building', 'Halter (Barbell)'),
              ('Muscle Building', 'Antrenman Bankı'),
              ('Muscle Building', 'Kablo Makinesi'),
              ('Strength Foundations', 'Halter (Barbell)'),
              ('Strength Foundations', 'Dambıl (Dumbbell)'),
              ('Strength Foundations', 'Antrenman Bankı'),
              ('Home Bodyweight', 'Yoga Matı'),
              ('Home Bodyweight', 'Ekipmansız (Vücut Ağırlığı)'),
              ('Core & Abs', 'Yoga Matı'),
              ('Core & Abs', 'Ekipmansız (Vücut Ağırlığı)'),
              ('Advanced Push', 'Halter (Barbell)'),
              ('Advanced Push', 'Dambıl (Dumbbell)'),
              ('Advanced Push', 'Antrenman Bankı'),
              ('Advanced Push', 'Kablo Makinesi'),
              ('Advanced Pull', 'Halter (Barbell)'),
              ('Advanced Pull', 'Dambıl (Dumbbell)'),
              ('Advanced Pull', 'Barfiks Barı'),
              ('Advanced Pull', 'Kablo Makinesi');
            """);
            migrationBuilder.Sql(ApplySql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Onceki katalog icerigi.
            migrationBuilder.Sql("""
            CREATE TEMP TABLE _workout ("Title" text, "DurationMin" integer, "Description" text, "ImageUrl" text) ON COMMIT DROP;
            INSERT INTO _workout VALUES
              ('Beginner Full Body', 35, 'Temel hareketlerle tüm kas gruplarını çalıştıran, düşük yoğunluklu bir başlangıç antrenmanı.', NULL),
              ('Upper Body Strength', 50, 'Göğüs, sırt, omuz ve kol kaslarını hedefleyen orta seviye bir üst vücut programı.', 'https://images.unsplash.com/photo-1690731033723-ad718c6e585a?auto=format&fit=crop&w=1200&q=80'),
              ('Lower Body Strength', 50, 'Bacak ve kalça kaslarını hedefleyen orta seviye bir alt vücut programı.', 'https://images.unsplash.com/photo-1675026918756-3413844ea9e5?auto=format&fit=crop&w=1200&q=80'),
              ('Push Day', 55, 'Push/Pull/Legs rutininin itiş gününü oluşturan, göğüs-omuz-triceps odaklı antrenman.', NULL),
              ('Pull Day', 55, 'Push/Pull/Legs rutininin çekiş gününü oluşturan, sırt-biceps odaklı antrenman.', NULL),
              ('Leg Day', 60, 'Push/Pull/Legs rutininin bacak gününü oluşturan, kapsamlı bir alt vücut antrenmanı.', NULL),
              ('Fat Loss HIIT', 30, 'Kısa dinlenme aralıklarıyla kalori yakımını maksimize eden interval antrenmanı.', NULL),
              ('Muscle Building', 60, 'Kas hipertrofisini hedefleyen, orta-yüksek hacimli bir antrenman.', 'https://images.unsplash.com/photo-1690731033723-ad718c6e585a?auto=format&fit=crop&w=1200&q=80'),
              ('Strength Foundations', 55, 'Büyük bileşik hareketlerle temel kuvveti geliştiren bir program.', NULL),
              ('Home Bodyweight', 30, 'Hiçbir ekipman gerektirmeyen, evde uygulanabilecek tam vücut antrenmanı.', NULL),
              ('Core & Abs', 25, 'Karın kaslarını ve core stabilitesini geliştiren odaklı bir antrenman.', NULL),
              ('Cardio Blast', 35, 'Kalp-damar sağlığını geliştiren, orta-yüksek tempolu bir kardiyo antrenmanı.', NULL),
              ('Advanced Push', 60, 'Deneyimli sporcular için yüksek yoğunluklu göğüs-omuz-triceps antrenmanı.', NULL),
              ('Advanced Pull', 60, 'Deneyimli sporcular için yüksek yoğunluklu sırt-biceps antrenmanı.', NULL),
              ('Flexibility & Mobility', 25, 'Düşük yoğunluklu hareketlerle esneklik, mobilite ve toparlanmayı destekleyen antrenman.', NULL);

            CREATE TEMP TABLE _exercise ("Title" text, "Order" integer, "Name" text, "Sets" integer, "Reps" integer, "RestSeconds" integer, "DurationSeconds" integer) ON COMMIT DROP;
            INSERT INTO _exercise VALUES
              ('Beginner Full Body', 1, 'Push-Up', 3, 10, 60, NULL),
              ('Beginner Full Body', 2, 'Leg Press', 3, 12, 90, NULL),
              ('Beginner Full Body', 3, 'Seated Cable Row', 3, 12, 60, NULL),
              ('Beginner Full Body', 4, 'Plank', 3, NULL, 30, 30),
              ('Beginner Full Body', 5, 'Jumping Jack', 3, NULL, 30, 45),
              ('Upper Body Strength', 1, 'Bench Press', 4, 8, 120, NULL),
              ('Upper Body Strength', 2, 'Barbell Row', 4, 8, 120, NULL),
              ('Upper Body Strength', 3, 'Shoulder Press', 3, 10, 90, NULL),
              ('Upper Body Strength', 4, 'Barbell Curl', 3, 12, 60, NULL),
              ('Upper Body Strength', 5, 'Triceps Pushdown', 3, 12, 60, NULL),
              ('Lower Body Strength', 1, 'Back Squat', 4, 8, 120, NULL),
              ('Lower Body Strength', 2, 'Romanian Deadlift', 4, 8, 120, NULL),
              ('Lower Body Strength', 3, 'Leg Press', 3, 12, 90, NULL),
              ('Lower Body Strength', 4, 'Walking Lunge', 3, 12, 60, NULL),
              ('Lower Body Strength', 5, 'Calf Raise', 3, 15, 45, NULL),
              ('Push Day', 1, 'Bench Press', 4, 8, 120, NULL),
              ('Push Day', 2, 'Incline Dumbbell Press', 3, 10, 90, NULL),
              ('Push Day', 3, 'Shoulder Press', 3, 10, 90, NULL),
              ('Push Day', 4, 'Lateral Raise', 3, 15, 45, NULL),
              ('Push Day', 5, 'Triceps Pushdown', 3, 12, 60, NULL),
              ('Push Day', 6, 'Dips', 3, 10, 90, NULL),
              ('Pull Day', 1, 'Deadlift', 4, 6, 150, NULL),
              ('Pull Day', 2, 'Barbell Row', 4, 8, 120, NULL),
              ('Pull Day', 3, 'Lat Pulldown', 3, 10, 90, NULL),
              ('Pull Day', 4, 'Pull-Up', 3, 8, 90, NULL),
              ('Pull Day', 5, 'Barbell Curl', 3, 12, 60, NULL),
              ('Leg Day', 1, 'Back Squat', 5, 6, 150, NULL),
              ('Leg Day', 2, 'Front Squat', 3, 8, 120, NULL),
              ('Leg Day', 3, 'Leg Curl', 3, 12, 60, NULL),
              ('Leg Day', 4, 'Leg Extension', 3, 12, 60, NULL),
              ('Leg Day', 5, 'Bulgarian Split Squat', 3, 10, 90, NULL),
              ('Leg Day', 6, 'Calf Raise', 4, 15, 45, NULL),
              ('Muscle Building', 1, 'Bench Press', 4, 10, 90, NULL),
              ('Muscle Building', 2, 'Barbell Row', 4, 10, 90, NULL),
              ('Muscle Building', 3, 'Back Squat', 4, 10, 120, NULL),
              ('Muscle Building', 4, 'Shoulder Press', 3, 12, 60, NULL),
              ('Muscle Building', 5, 'Barbell Curl', 3, 12, 60, NULL),
              ('Strength Foundations', 1, 'Back Squat', 5, 5, 150, NULL),
              ('Strength Foundations', 2, 'Deadlift', 5, 5, 150, NULL),
              ('Strength Foundations', 3, 'Bench Press', 5, 5, 150, NULL),
              ('Strength Foundations', 4, 'Barbell Row', 4, 8, 120, NULL),
              ('Strength Foundations', 5, 'Overhead Triceps Extension', 3, 12, 60, NULL),
              ('Home Bodyweight', 1, 'Push-Up', 3, 12, 60, NULL),
              ('Home Bodyweight', 2, 'Plank', 3, NULL, 30, 30),
              ('Home Bodyweight', 3, 'Glute Bridge', 3, 15, 45, NULL),
              ('Home Bodyweight', 4, 'Mountain Climber', 3, NULL, 30, 40),
              ('Home Bodyweight', 5, 'Jumping Jack', 3, NULL, 30, 45),
              ('Home Bodyweight', 6, 'Russian Twist', 3, 20, 45, NULL),
              ('Core & Abs', 1, 'Plank', 3, NULL, 30, 40),
              ('Core & Abs', 2, 'Crunch', 3, 20, 30, NULL),
              ('Core & Abs', 3, 'Russian Twist', 3, 20, 30, NULL),
              ('Core & Abs', 4, 'Hanging Leg Raise', 3, 10, 60, NULL),
              ('Core & Abs', 5, 'Mountain Climber', 3, NULL, 30, 40),
              ('Advanced Push', 1, 'Bench Press', 5, 6, 150, NULL),
              ('Advanced Push', 2, 'Dips', 4, 10, 90, NULL),
              ('Advanced Push', 3, 'Arnold Press', 4, 10, 90, NULL),
              ('Advanced Push', 4, 'Skull Crusher', 3, 12, 60, NULL),
              ('Advanced Push', 5, 'Cable Crossover', 3, 15, 45, NULL),
              ('Advanced Pull', 1, 'Deadlift', 5, 5, 150, NULL),
              ('Advanced Pull', 2, 'Pull-Up', 4, 8, 120, NULL),
              ('Advanced Pull', 3, 'Barbell Row', 4, 8, 120, NULL),
              ('Advanced Pull', 4, 'Single-Arm Dumbbell Row', 3, 12, 60, NULL),
              ('Advanced Pull', 5, 'Hanging Leg Raise', 3, 10, 60, NULL);

            CREATE TEMP TABLE _equipment ("Title" text, "Name" text) ON COMMIT DROP;
            INSERT INTO _equipment VALUES
              ('Beginner Full Body', 'Antrenman Bankı'),
              ('Beginner Full Body', 'Ekipmansız (Vücut Ağırlığı)'),
              ('Upper Body Strength', 'Halter (Barbell)'),
              ('Upper Body Strength', 'Dambıl (Dumbbell)'),
              ('Upper Body Strength', 'Antrenman Bankı'),
              ('Lower Body Strength', 'Halter (Barbell)'),
              ('Lower Body Strength', 'Dambıl (Dumbbell)'),
              ('Push Day', 'Halter (Barbell)'),
              ('Push Day', 'Dambıl (Dumbbell)'),
              ('Push Day', 'Kablo Makinesi'),
              ('Pull Day', 'Halter (Barbell)'),
              ('Pull Day', 'Barfiks Barı'),
              ('Pull Day', 'Kablo Makinesi'),
              ('Leg Day', 'Halter (Barbell)'),
              ('Leg Day', 'Dambıl (Dumbbell)'),
              ('Muscle Building', 'Halter (Barbell)'),
              ('Muscle Building', 'Dambıl (Dumbbell)'),
              ('Strength Foundations', 'Halter (Barbell)'),
              ('Strength Foundations', 'Antrenman Bankı'),
              ('Home Bodyweight', 'Yoga Matı'),
              ('Home Bodyweight', 'Ekipmansız (Vücut Ağırlığı)'),
              ('Core & Abs', 'Yoga Matı'),
              ('Core & Abs', 'Ekipmansız (Vücut Ağırlığı)'),
              ('Advanced Push', 'Halter (Barbell)'),
              ('Advanced Push', 'Dambıl (Dumbbell)'),
              ('Advanced Push', 'Kablo Makinesi'),
              ('Advanced Pull', 'Halter (Barbell)'),
              ('Advanced Pull', 'Dambıl (Dumbbell)'),
              ('Advanced Pull', 'Barfiks Barı');
            """);
            migrationBuilder.Sql(ApplySql);
        }

        private const string ApplySql = """
            CREATE TEMP TABLE _target ON COMMIT DROP AS
            SELECT w."Id", t.*
            FROM _workout t
            JOIN workout."Workout" w ON w."Title" = t."Title"
            WHERE NOT EXISTS (
              SELECT 1 FROM _exercise e
              WHERE e."Title" = t."Title"
                AND NOT EXISTS (SELECT 1 FROM workout."Exercise" x WHERE x."Name" = e."Name"));

            UPDATE workout."Workout" w
            SET "DurationMin" = t."DurationMin", "Description" = t."Description", "ImageUrl" = t."ImageUrl", "UpdatedAt" = now()
            FROM _target t
            WHERE w."Id" = t."Id";

            -- _exercise'de satiri olmayan antrenmanlarin (HIIT, kardiyo, mobilite) hareketleri korunur.
            DELETE FROM workout."WorkoutExercise" we
            USING _target t
            WHERE we."WorkoutId" = t."Id" AND EXISTS (SELECT 1 FROM _exercise e WHERE e."Title" = t."Title");

            -- Canli sema admin uygulamasindan geldigi icin Id sutununun kimlik (identity) olup olmadigi ortama gore
            -- degisebilir: kimlikse veritabani uretir, degilse Id max + sira ile verilir.
            DO $$
            BEGIN
              IF EXISTS (SELECT 1 FROM information_schema.columns
                         WHERE table_schema = 'workout' AND table_name = 'WorkoutExercise' AND column_name = 'Id'
                           AND (is_identity = 'YES' OR column_default IS NOT NULL)) THEN
                INSERT INTO workout."WorkoutExercise" ("WorkoutId", "ExerciseId", "Order", "Sets", "Reps", "RestSeconds", "DurationSeconds", "IsOptional", "CreatedAt")
                SELECT t."Id", (SELECT min(x."Id") FROM workout."Exercise" x WHERE x."Name" = e."Name"),
                       e."Order", e."Sets", e."Reps", e."RestSeconds", e."DurationSeconds", FALSE, now()
                FROM _target t
                JOIN _exercise e ON e."Title" = t."Title";
              ELSE
                INSERT INTO workout."WorkoutExercise" ("Id", "WorkoutId", "ExerciseId", "Order", "Sets", "Reps", "RestSeconds", "DurationSeconds", "IsOptional", "CreatedAt")
                SELECT (SELECT COALESCE(max("Id"), 0) FROM workout."WorkoutExercise") + row_number() OVER (ORDER BY t."Id", e."Order"),
                       t."Id", (SELECT min(x."Id") FROM workout."Exercise" x WHERE x."Name" = e."Name"),
                       e."Order", e."Sets", e."Reps", e."RestSeconds", e."DurationSeconds", FALSE, now()
                FROM _target t
                JOIN _exercise e ON e."Title" = t."Title";
              END IF;
            END $$;

            DELETE FROM workout."WorkoutEquipment" we
            USING _target t
            WHERE we."WorkoutId" = t."Id" AND EXISTS (SELECT 1 FROM _equipment e WHERE e."Title" = t."Title");

            -- Anahtar WorkoutId + EquipmentId; Id canlida kimlik sutunu degil ve bos gecilemiyor.
            DO $$
            BEGIN
              IF EXISTS (SELECT 1 FROM information_schema.columns
                         WHERE table_schema = 'workout' AND table_name = 'WorkoutEquipment' AND column_name = 'Id'
                           AND (is_identity = 'YES' OR column_default IS NOT NULL)) THEN
                INSERT INTO workout."WorkoutEquipment" ("WorkoutId", "EquipmentId", "CreatedAt")
                SELECT DISTINCT t."Id", q."Id", now()
                FROM _target t
                JOIN _equipment e ON e."Title" = t."Title"
                JOIN workout."Equipment" q ON q."Name" = e."Name";
              ELSE
                INSERT INTO workout."WorkoutEquipment" ("Id", "WorkoutId", "EquipmentId", "CreatedAt")
                SELECT (SELECT COALESCE(max("Id"), 0) FROM workout."WorkoutEquipment") + row_number() OVER (ORDER BY p."WorkoutId", p."EquipmentId"),
                       p."WorkoutId", p."EquipmentId", now()
                FROM (SELECT DISTINCT t."Id" AS "WorkoutId", q."Id" AS "EquipmentId"
                      FROM _target t
                      JOIN _equipment e ON e."Title" = t."Title"
                      JOIN workout."Equipment" q ON q."Name" = e."Name") p;
              END IF;
            END $$;

            DROP TABLE _target, _workout, _exercise, _equipment;
            """;
    }
}
